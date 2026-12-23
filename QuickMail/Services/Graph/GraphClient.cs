using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Models;

namespace QuickMail.Services.Graph;

/// <summary>
/// Thin <see cref="HttpClient"/> wrapper over the Microsoft Graph v1.0 endpoint. Adds the bearer
/// token (Graph scopes) per request, follows <c>@odata.nextLink</c> for collections, and retries
/// on HTTP 429 honoring <c>Retry-After</c>. A raw HttpClient (not the Graph SDK) keeps the
/// published binary small, per the dev spec.
/// </summary>
public sealed class GraphClient : IDisposable
{
    // Production default; overridable so tests can point the client at an in-process fake
    // (WireMock) HTTP server — see live-content testing plan (issue #304), Tier 2.
    private readonly string _baseUrl;
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly IOAuthService _oauth;
    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly TimeSpan _retryDelayWhenNoHeader;

    // Per-async-flow HTTP request counter for the #462 sweep instrumentation. A caller opens a scope
    // (BeginRequestCount) and every Graph request made on that same async flow increments its box —
    // so the sweep can count exactly the requests one folder cost, unaffected by concurrent Graph
    // activity (delta poll, user navigation) running on other flows. Null when nobody is counting, so
    // the hot path costs a single null check. AsyncLocal flows across await/ConfigureAwait boundaries.
    private static readonly AsyncLocal<StrongBox<long>?> RequestCountScope = new();

    /// <summary>
    /// Counts Graph HTTP requests made on the current async flow until disposed (#462). Restores the
    /// previous scope on dispose so scopes nest safely, and a <c>using</c> makes the count
    /// exception-safe (a throwing folder can't leave the scope attached to the flow). Diagnostic only.
    /// </summary>
    public sealed class RequestScope : IDisposable
    {
        private readonly StrongBox<long>? _previous;
        private readonly StrongBox<long> _box;
        internal RequestScope()
        {
            _previous = RequestCountScope.Value;
            _box = new StrongBox<long>(0);
            RequestCountScope.Value = _box;
        }
        /// <summary>Requests counted so far on this flow.</summary>
        public long Count => Interlocked.Read(ref _box.Value);
        public void Dispose() => RequestCountScope.Value = _previous;
    }

    /// <summary>Begin a request-count scope on the current async flow (#462). Diagnostic only.</summary>
    public static RequestScope BeginRequestCount() => new();

    public GraphClient(IOAuthService oauth, HttpClient? http = null, TimeSpan? defaultRetryDelay = null, string? baseUrl = null)
    {
        _oauth = oauth;
        _baseUrl = baseUrl ?? "https://graph.microsoft.com/v1.0";
        _http = http ?? new HttpClient();
        _ownsHttp = http is null;
        // Used only when a 429 response omits a Retry-After header. Injectable so tests don't wait.
        _retryDelayWhenNoHeader = defaultRetryDelay ?? TimeSpan.FromSeconds(2);
    }

    public Task<T?> GetAsync<T>(AccountModel account, string path, CancellationToken ct = default)
        => GetAsync<T>(account, path, headers: null, ct);

    /// <summary>GET with extra request headers — e.g. <c>Prefer: IdType="ImmutableId"</c> (#366).</summary>
    public async Task<T?> GetAsync<T>(AccountModel account, string path,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Get, path, null, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<T>(JsonOpts, ct);
    }

    /// <summary>
    /// GETs a single object with an explicit token scope set, optionally silent-only. The
    /// scope-carrying counterpart of <see cref="GetAsync{T}(AccountModel, string, CancellationToken)"/>,
    /// which acquires its token interactively — background and post-write calendar work must never
    /// raise a sign-in, so it cannot use that one.
    /// </summary>
    public async Task<T?> GetAsync<T>(AccountModel account, string path,
        string[]? scopes, bool silentOnly, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Get, path, null, scopes, silentOnly, headers: null, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<T>(JsonOpts, ct);
    }

    /// <summary>GET a collection, following <c>@odata.nextLink</c> until exhausted.</summary>
    public Task<List<T>> GetAllPagesAsync<T>(AccountModel account, string path, CancellationToken ct = default)
        => GetAllPagesAsync<T>(account, path, null, ct);

    /// <summary>
    /// GET a collection with an explicit token scope set, following <c>@odata.nextLink</c> until
    /// exhausted. Used by contact sync (issue #256) to request Graph <c>Contacts.Read</c>/
    /// <c>People.Read</c> rather than the account's default mail scopes. A null <paramref name="scopes"/>
    /// uses the account's default scopes (identical to the two-argument overload).
    /// </summary>
    public Task<List<T>> GetAllPagesAsync<T>(AccountModel account, string path, string[]? scopes, CancellationToken ct = default)
        => GetAllPagesAsync<T>(account, path, scopes, silentOnly: false, ct);

    /// <summary>
    /// As the scope-aware overload, but when <paramref name="silentOnly"/> is true the bearer token
    /// is acquired without any interactive fallback (issue #256): contact sync can run inside the
    /// modal address book, where launching an embedded WebView2 sign-in could deadlock the UI thread.
    /// A missing/expired grant surfaces as <see cref="InteractiveSignInRequiredException"/>.
    /// </summary>
    public Task<List<T>> GetAllPagesAsync<T>(AccountModel account, string path, string[]? scopes, bool silentOnly, CancellationToken ct = default)
        => GetAllPagesAsync<T>(account, path, scopes, silentOnly, headers: null, ct);

    /// <summary>
    /// As the silent-aware overload, plus extra request headers applied to every page request.
    /// Used by calendar sync (<c>Prefer: outlook.timezone="UTC"</c>) and by mail message-id / trash
    /// enumeration (<c>Prefer: IdType="ImmutableId"</c>, #366). Folder enumeration does NOT send the
    /// header — the Prefer id-type governs message ids, not <c>mailFolder</c> ids.
    /// </summary>
    public Task<List<T>> GetAllPagesAsync<T>(AccountModel account, string path, string[]? scopes, bool silentOnly,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
        => GetAllPagesAsync<T>(account, path, scopes, silentOnly, headers, onPage: null, ct);

    /// <summary>As above, calling <paramref name="onPage"/> with the number of each page as it arrives.</summary>
    public async Task<List<T>> GetAllPagesAsync<T>(AccountModel account, string path, string[]? scopes, bool silentOnly,
        IReadOnlyDictionary<string, string>? headers, Action<int>? onPage, CancellationToken ct = default)
    {
        var all = new List<T>();
        var pages = 0;
        string? next = path;
        while (!string.IsNullOrEmpty(next))
        {
            using var resp = await SendAsync(account, HttpMethod.Get, next, null, scopes, silentOnly, headers, ct);
            await EnsureSuccessAsync(resp, ct);
            var page = await resp.Content.ReadFromJsonAsync<GraphCollection<T>>(JsonOpts, ct);
            onPage?.Invoke(++pages);
            if (page?.Value != null) all.AddRange(page.Value);
            next = page?.NextLink; // absolute URL; SendAsync passes it through unchanged
        }
        return all;
    }

    public Task PatchAsync(AccountModel account, string path, object body, CancellationToken ct = default)
        => PatchAsync(account, path, body, headers: null, ct);

    /// <summary>PATCH with extra request headers — e.g. immutable-id Prefer on a message patch (#366).</summary>
    public async Task PatchAsync(AccountModel account, string path, object body,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(body, JsonOpts);
        using var resp = await SendAsync(account, HttpMethod.Patch, path,
            () => new StringContent(json, Encoding.UTF8, "application/json"), scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    /// <summary>
    /// POSTs an already-encoded raw body with an explicit content type. Used by the Graph send
    /// path: <c>/me/sendMail</c> takes a base64-encoded MIME message as <c>text/plain</c>.
    /// </summary>
    public async Task PostRawAsync(AccountModel account, string path, byte[] body, string contentType, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Post, path, () =>
        {
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            return content;
        }, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    /// <summary>POSTs a JSON body and ignores the response payload (move/copy/folder operations).</summary>
    public Task PostAsync(AccountModel account, string path, object body, CancellationToken ct = default)
        => PostAsync(account, path, body, headers: null, ct);

    /// <summary>POST with extra request headers — e.g. immutable-id Prefer on a message move/copy (#366).</summary>
    public async Task PostAsync(AccountModel account, string path, object body,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(body, JsonOpts);
        using var resp = await SendAsync(account, HttpMethod.Post, path,
            () => new StringContent(json, Encoding.UTF8, "application/json"), scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    /// <summary>
    /// POSTs a JSON body with an explicit token scope set (optionally silent-only, with extra
    /// headers) and deserializes the JSON response. Used by calendar sync to create an event
    /// (<c>POST /me/events</c>) under the calendar scopes and read back the created event.
    /// </summary>
    public async Task<T?> PostReadAsync<T>(AccountModel account, string path, object body,
        string[]? scopes, bool silentOnly, IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(body, JsonOpts);
        using var resp = await SendAsync(account, HttpMethod.Post, path,
            () => new StringContent(json, Encoding.UTF8, "application/json"), scopes, silentOnly, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<T>(JsonOpts, ct);
    }

    /// <summary>
    /// POSTs an already-encoded raw body and deserializes the JSON response. Used to create a draft
    /// from MIME (<c>POST /me/messages</c>), where the created message's id is needed back.
    /// </summary>
    public Task<T?> PostRawReadAsync<T>(
        AccountModel account, string path, byte[] body, string contentType, CancellationToken ct = default)
        => PostRawReadAsync<T>(account, path, body, contentType, headers: null, ct);

    /// <summary>As above, with extra request headers (e.g. immutable-id Prefer for the draft read-back, #366).</summary>
    public async Task<T?> PostRawReadAsync<T>(
        AccountModel account, string path, byte[] body, string contentType,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Post, path, () =>
        {
            var content = new ByteArrayContent(body);
            content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            return content;
        }, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<T>(JsonOpts, ct);
    }

    /// <summary>DELETEs a resource (permanent message delete, folder delete).</summary>
    public Task DeleteAsync(AccountModel account, string path, CancellationToken ct = default)
        => DeleteAsync(account, path, headers: null, ct);

    /// <summary>DELETE with extra request headers — e.g. immutable-id Prefer on a message delete (#366).</summary>
    public async Task DeleteAsync(AccountModel account, string path,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Delete, path, null, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    /// <summary>
    /// PATCHes a JSON body with an explicit token scope set and deserializes the JSON response.
    /// Used by calendar write-back to update an event (<c>PATCH /me/events/{id}</c>) under the
    /// calendar scopes and read back the server's updated copy.
    /// </summary>
    public async Task<T?> PatchReadAsync<T>(AccountModel account, string path, object body,
        string[]? scopes, bool silentOnly, IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(body, JsonOpts);
        using var resp = await SendAsync(account, HttpMethod.Patch, path,
            () => new StringContent(json, Encoding.UTF8, "application/json"), scopes, silentOnly, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadFromJsonAsync<T>(JsonOpts, ct);
    }

    /// <summary>DELETEs a resource under an explicit token scope set (calendar write-back).</summary>
    public async Task DeleteAsync(AccountModel account, string path,
        string[]? scopes, bool silentOnly, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Delete, path, null, scopes, silentOnly, headers: null, ct);
        await EnsureSuccessAsync(resp, ct);
    }

    /// <summary>GETs a raw byte payload (attachment <c>$value</c> download).</summary>
    public Task<byte[]> GetBytesAsync(AccountModel account, string path, CancellationToken ct = default)
        => GetBytesAsync(account, path, headers: null, ct);

    /// <summary>As above, with extra request headers (e.g. immutable-id Prefer, #366).</summary>
    public async Task<byte[]> GetBytesAsync(AccountModel account, string path,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Get, path, null, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        return await resp.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>
    /// A GET whose body is streamed into <paramref name="destination"/> rather than read into memory
    /// whole — for a message's MIME, which can be hundreds of megabytes (#728).
    /// </summary>
    public async Task CopyToAsync(AccountModel account, string path,
        IReadOnlyDictionary<string, string>? headers, System.IO.Stream destination, CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Get, path, null, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        await using var body = await resp.Content.ReadAsStreamAsync(ct);
        await body.CopyToAsync(destination, ct);
    }

    /// <summary>
    /// A GET whose body <paramref name="read"/> reads as a stream, for as much of it as it wants:
    /// the response is disposed when it returns, so a reader that stops early (the header block at
    /// the start of a message's MIME) does not download the rest. HttpClient may drain a bounded
    /// amount more on dispose to reuse the connection; a large body is not read.
    /// </summary>
    public async Task<T> ReadAsync<T>(AccountModel account, string path,
        IReadOnlyDictionary<string, string>? headers, Func<System.IO.Stream, CancellationToken, Task<T>> read,
        CancellationToken ct = default)
    {
        using var resp = await SendAsync(account, HttpMethod.Get, path, null, scopes: null, silentOnly: false, headers, ct);
        await EnsureSuccessAsync(resp, ct);
        await using var body = await resp.Content.ReadAsStreamAsync(ct);
        return await read(body, ct);
    }

    private Task<HttpResponseMessage> SendAsync(
        AccountModel account, HttpMethod method, string pathOrUrl, Func<HttpContent>? contentFactory, CancellationToken ct)
        => SendAsync(account, method, pathOrUrl, contentFactory, null, silentOnly: false, headers: null, ct);

    /// <summary>
    /// #31: a shared mailbox is read through its parent's token but against the shared address's own
    /// messages, so every <c>/me</c>-relative Graph path becomes <c>/users/{SharedAddress}</c>. Keeping
    /// this rewrite in the one request funnel lets <see cref="GraphMailService"/> keep writing <c>/me</c>
    /// everywhere. Only mail paths (<c>/users/{addr}/mailFolders…</c>, <c>/messages…</c>) are used for a
    /// shared account — the parent's delegated <c>Mail.ReadWrite.Shared</c> covers those; the bare
    /// <c>/users/{addr}</c> directory object is never requested (it would need a directory permission we
    /// don't hold). Absolute follow-on URLs already point at the shared mailbox and never reach here.
    /// </summary>
    private static string ApplySharedRoot(AccountModel account, string path)
    {
        if (!account.IsShared) return path;
        // Always rewrite for a shared account — never fall through to /me, which is the PARENT's mailbox.
        // A missing SharedAddress is an upstream bug (the add dialog requires one); it yields /users// and
        // a clean 404 → disconnected, which is far safer than silently reading the parent's mail here.
        if (path.Equals("/me", StringComparison.Ordinal)
            || path.StartsWith("/me/", StringComparison.Ordinal)
            || path.StartsWith("/me?", StringComparison.Ordinal))
            return $"/users/{account.SharedAddress}" + path["/me".Length..];
        return path;
    }

    private async Task<HttpResponseMessage> SendAsync(
        AccountModel account, HttpMethod method, string pathOrUrl, Func<HttpContent>? contentFactory, string[]? scopes, bool silentOnly,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        var url = pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? pathOrUrl                              // absolute @odata.nextLink — already the right mailbox
            : _baseUrl + ApplySharedRoot(account, pathOrUrl);

        // Up to 3 attempts to ride out HTTP 429 throttling.
        for (int attempt = 0; ; attempt++)
        {
            // Default (scopes == null): per-account default scopes (DefaultScopesFor) — explicit Graph
            // mail scopes for BOTH personal (#217) and work/school (#511; `.default` is no longer used
            // on the mail path at all, and is not coming back — see OAuthService). An explicit scope
            // set is passed only by contact sync (Graph Contacts.Read/People.Read), which also asks for
            // silent-only acquisition so it never opens an interactive window.
            var token = scopes is null
                ? await _oauth.GetAccessTokenAsync(account, ct)
                : silentOnly
                    ? await _oauth.GetAccessTokenSilentAsync(account, scopes, ct)
                    : await _oauth.GetAccessTokenAsync(account, scopes, ct);
            using var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (headers != null)
                foreach (var (name, value) in headers)
                    req.Headers.TryAddWithoutValidation(name, value);
            if (contentFactory != null)
                req.Content = contentFactory(); // fresh per attempt — content can't be resent after a 429

            // #462 diagnostic: count each physical request (retries included) on a scoped async flow.
            if (RequestCountScope.Value is { } counter) Interlocked.Increment(ref counter.Value);

            var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (resp.StatusCode != (HttpStatusCode)429 || attempt >= 2)
                return resp;

            var delay = resp.Headers.RetryAfter?.Delta ?? _retryDelayWhenNoHeader;
            resp.Dispose();
            await Task.Delay(delay, ct);
        }
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        if (resp.IsSuccessStatusCode) return;
        var body = await resp.Content.ReadAsStringAsync(ct);
        // Carry the status code on the exception (not just in the message text) so callers can
        // branch on it without string-parsing — e.g. server rules mapping 403 to a typed
        // consent-required exception. The message is unchanged.
        throw new HttpRequestException(
            $"Graph request failed ({(int)resp.StatusCode} {resp.StatusCode}): {Truncate(body, 500)}",
            inner: null, statusCode: resp.StatusCode);
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }
}
