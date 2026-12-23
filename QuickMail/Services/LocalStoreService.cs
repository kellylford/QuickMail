using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using QuickMail.Helpers;
using QuickMail.Models;

namespace QuickMail.Services;

public partial class LocalStoreService : ILocalStoreService
{
    private readonly string _connectionString;
    private readonly string _dbPath;

    public LocalStoreService(ProfileContext profile)
    {
        _dbPath = Path.Combine(profile.ProfileDir, "mail.db");
        _connectionString = $"Data Source={_dbPath};Mode=ReadWriteCreate;";
    }

    public void Initialize()
    {
        // Pre-migration backup: if we're upgrading from a pre-v2 (INTEGER unique_id) database,
        // copy mail.db to mail.db.pre-v2 before touching it. The v2 migration is one-way, so the
        // backup is the safety net. Preserved indefinitely; the user can delete it manually.
        if (File.Exists(_dbPath))
        {
            using var probe = new SqliteConnection($"Data Source={_dbPath};Mode=ReadOnly;");
            probe.Open();
            if (GetUserVersion(probe) < 2)
            {
                var backupPath = _dbPath + ".pre-v2";
                File.Copy(_dbPath, backupPath, overwrite: true);
                LogService.Log($"LocalStoreService: backed up mail.db to {backupPath} before v2 migration");
            }
        }

        using var conn = Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA journal_mode=WAL;

            CREATE TABLE IF NOT EXISTS MessageSummary (
                unique_id    TEXT    NOT NULL,
                account_id   TEXT    NOT NULL,
                folder_name  TEXT    NOT NULL,
                from_disp    TEXT    NOT NULL DEFAULT '',
                to_addr      TEXT    NOT NULL DEFAULT '',
                subject      TEXT    NOT NULL DEFAULT '',
                date_ticks   INTEGER NOT NULL,
                is_read      INTEGER NOT NULL DEFAULT 0,
                preview_text TEXT    NOT NULL DEFAULT '',
                is_replied   INTEGER NOT NULL DEFAULT 0,
                is_forwarded INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (unique_id, account_id, folder_name)
            );
            CREATE INDEX IF NOT EXISTS idx_summary_date
                ON MessageSummary(date_ticks DESC);

            CREATE TABLE IF NOT EXISTS MessageDetail (
                unique_id   TEXT    NOT NULL,
                account_id  TEXT    NOT NULL,
                folder_name TEXT    NOT NULL,
                to_addr     TEXT    NOT NULL DEFAULT '',
                cc          TEXT    NOT NULL DEFAULT '',
                reply_to    TEXT    NOT NULL DEFAULT '',
                plain_body  TEXT    NOT NULL DEFAULT '',
                html_body   TEXT    NOT NULL DEFAULT '',
                PRIMARY KEY (unique_id, account_id, folder_name)
            );
            """;
        cmd.ExecuteNonQuery();

        // Migration: add columns added after initial release.
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN to_addr        TEXT    NOT NULL DEFAULT '';");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN preview_text  TEXT    NOT NULL DEFAULT '';");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN is_replied    INTEGER NOT NULL DEFAULT 0;");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN is_forwarded  INTEGER NOT NULL DEFAULT 0;");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN has_attachments INTEGER NOT NULL DEFAULT 0;");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN is_mailing_list INTEGER NOT NULL DEFAULT 0;");
        RunMigration(conn, "ALTER TABLE MessageDetail ADD COLUMN attachments_json TEXT DEFAULT NULL;");
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN flag_id TEXT DEFAULT NULL;");
        RunMigration(conn, "ALTER TABLE MessageDetail ADD COLUMN calendar_ics TEXT DEFAULT NULL;");
        // Stable RFC 5322 Message-ID for collapsing duplicate copies across folders (issue #220).
        // Adds the column for DBs already past the v1→v2 rebuild; fresh/v1 DBs get it from the
        // rebuild's schema below. No index: deduplication runs in memory (MessageDeduplicator), so
        // nothing queries this column — an index would only add upsert write cost.
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN internet_message_id TEXT NOT NULL DEFAULT '';");

        // CalendarEvent table (schema v4). Additive — no existing table touched.
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS CalendarEvent (
                uid              TEXT    NOT NULL,
                account_id       TEXT    NOT NULL,
                summary          TEXT    NOT NULL DEFAULT '',
                description      TEXT    NOT NULL DEFAULT '',
                location         TEXT    NOT NULL DEFAULT '',
                organizer        TEXT    NOT NULL DEFAULT '',
                organizer_name   TEXT    NOT NULL DEFAULT '',
                start_time_ticks INTEGER DEFAULT NULL,
                end_time_ticks   INTEGER DEFAULT NULL,
                sequence         TEXT    DEFAULT NULL,
                method           TEXT    DEFAULT NULL,
                source_message_id TEXT   NOT NULL DEFAULT '',
                source_folder    TEXT    NOT NULL DEFAULT '',
                response_status  INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (uid, account_id)
            );
            CREATE INDEX IF NOT EXISTS idx_calendar_start
                ON CalendarEvent(start_time_ticks);
            """;
        cmd.ExecuteNonQuery();

        // All-day flag for locally-authored appointments. Idempotent ALTER (RunMigration ignores
        // "duplicate column" on databases that already have it).
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN is_all_day INTEGER NOT NULL DEFAULT 0;");

        // RRULE string for repeating appointments (null for one-offs). Idempotent ALTER.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN recurrence_rule TEXT DEFAULT NULL;");

        // Excluded occurrence starts for a recurring master ("delete just this one"). Idempotent ALTER.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN exdates TEXT DEFAULT NULL;");

        // Marks rows pulled from a Microsoft (Graph) calendar by GraphCalendarSyncService (M4
        // read-down v1). Graph rows are replaced wholesale per sync and must be excluded from the
        // invite harvest and orphan cleanup; account deletion still cascades by account_id.
        // Idempotent ALTER, mirroring is_all_day.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN is_graph INTEGER NOT NULL DEFAULT 0;");

        // Per-calendar tagging (multi-calendar-per-account): the specific server calendar a synced
        // row belongs to, so one account's calendars show as separate tree nodes. Empty for local /
        // invite-harvested rows. Unversioned idempotent ALTERs, like is_all_day/is_graph above.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN calendar_id   TEXT NOT NULL DEFAULT '';");
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN calendar_name TEXT NOT NULL DEFAULT '';");

        // CalDAV resource href for a server-synced iCloud row — the real URL the event lives at on
        // the server (Apple names iPhone/web-created resources randomly, ≠ UID), so edit/delete can
        // target it instead of a reconstructed {collection}/{uid}.ics. Empty for Graph/Google/local/
        // invite rows. Unversioned idempotent ALTER, like calendar_id/calendar_name above.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN resource_url TEXT NOT NULL DEFAULT '';");

        // The provider's own kind for a server-synced event (Google's eventType: birthday,
        // outOfOffice, ...), kept so a refused edit or delete can name the reason (#326). Empty for
        // ordinary events and every non-Google row. Unversioned idempotent ALTER, like resource_url.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN event_type TEXT NOT NULL DEFAULT '';");

        // The people invited to an appointment (#866), as JSON (EventAttendees.ToJson). Empty when
        // nobody is invited. Unversioned idempotent ALTER, like event_type.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN attendees_json TEXT NOT NULL DEFAULT '';");

        // Whether the provider says the user organizes the meeting (CalendarEvent.UserIsOrganizer):
        // 1, 0, or NULL for "not said". Unversioned idempotent ALTER, like attendees_json.
        RunMigration(conn, "ALTER TABLE CalendarEvent ADD COLUMN user_organizes INTEGER NULL;");

        // CalendarSource table: an account's real calendar list, as the provider reports it.
        //
        // The calendar list used to be derived with SELECT DISTINCT over CalendarEvent — the
        // calendars that happened to have synced rows. That is not the same set: a calendar with no
        // events in the sync window was invisible, so it had no tree node and could not be picked
        // as a save target, which made filing the FIRST appointment into a calendar impossible. And
        // an events-derived list has nowhere to record whether a calendar can be written to, so a
        // holidays feed looked exactly like the user's own calendar.
        //
        // Additive, no existing table touched, so no user_version bump — same reasoning as
        // CalendarEvent above. LoadCalendarSourcesAsync still falls back to the old derivation for
        // an account with no rows here, so an upgraded profile keeps its tree until the first sync.
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS CalendarSource (
                account_id    TEXT    NOT NULL,
                calendar_id   TEXT    NOT NULL,
                calendar_name TEXT    NOT NULL DEFAULT '',
                can_write     INTEGER NOT NULL DEFAULT 1,
                PRIMARY KEY (account_id, calendar_id)
            );
            """;
        cmd.ExecuteNonQuery();

        // Folder table (#516). The folder list used to live only in MainViewModel._cachedFolders,
        // filled by GetFoldersAsync after connect — so at launch nothing knew which folders existed,
        // let alone which were Inboxes. That made a startup folder impossible to honour before the
        // network came up, and left the folder tree showing only the virtual aggregates. Persisting
        // the list makes both work offline. Additive, no existing table touched, so no user_version
        // bump is needed (same reasoning as CalendarEvent above).
        //
        // SuppressUnreadCount is deliberately NOT a column — it is derived from Kind on the model.
        // Header rows are synthesized by RebuildFolderListFromCache and are never stored.
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Folder (
                account_id            TEXT    NOT NULL,
                full_name             TEXT    NOT NULL,
                display_name          TEXT    NOT NULL DEFAULT '',
                parent_id             TEXT    DEFAULT NULL,
                kind                  INTEGER NOT NULL DEFAULT 0,
                exclude_from_all_mail INTEGER NOT NULL DEFAULT 0,
                unread_count          INTEGER NOT NULL DEFAULT 0,
                message_count         INTEGER NOT NULL DEFAULT 0,
                sort_order            INTEGER NOT NULL DEFAULT 0,
                own_standard          INTEGER DEFAULT NULL,
                PRIMARY KEY (account_id, full_name)
            );

            CREATE TABLE IF NOT EXISTS Pop3CollectedUidl (
                account_id TEXT NOT NULL,
                uidl       TEXT NOT NULL,
                PRIMARY KEY (account_id, uidl)
            );

            -- Folders the user made on a POP3 account (#794). User-authored, not cache: the Folder
            -- table above is rewritten from each backend's listing, and for a POP3 account this
            -- table is where that listing comes from. parent_id is NULL at the top level, else a
            -- built-in folder's name or another row's id.
            CREATE TABLE IF NOT EXISTS Pop3LocalFolder (
                account_id   TEXT NOT NULL,
                id           TEXT NOT NULL,
                display_name TEXT NOT NULL,
                parent_id    TEXT DEFAULT NULL,
                PRIMARY KEY (account_id, id)
            );
            """;
        cmd.ExecuteNonQuery();

        // Whether a folder with a kind is the account's own of that kind, or a user folder that only
        // shares the name (#1281). NULL, as on rows cached before it, counts as the account's own.
        RunMigration(conn, "ALTER TABLE Folder ADD COLUMN own_standard INTEGER DEFAULT NULL;");

        // Outbox (#637): mail written on this computer while the server could not be reached — drafts
        // waiting to upload and messages waiting to send. The compose model is kept as JSON so a row
        // reopens in the compose window losslessly (Bcc, Markdown source, mode, reply linkage all
        // survive, which a MIME round-trip loses); attachment bytes sit in their own rows so listing
        // the Outbox never reads them. User-authored, not cache: ClearCachedMailAsync leaves these
        // alone and only DeleteAccountDataAsync removes them. Additive, so no user_version bump.
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Outbox (
                id                 TEXT    NOT NULL PRIMARY KEY,
                account_id         TEXT    NOT NULL,
                kind               INTEGER NOT NULL,
                state              INTEGER NOT NULL DEFAULT 0,
                created_ticks      INTEGER NOT NULL,
                updated_ticks      INTEGER NOT NULL,
                attempts           INTEGER NOT NULL DEFAULT 0,
                last_error         TEXT    DEFAULT NULL,
                next_attempt_ticks INTEGER DEFAULT NULL,
                replace_draft_id   TEXT    DEFAULT NULL,
                draft_folder_name  TEXT    DEFAULT NULL,
                subject            TEXT    NOT NULL DEFAULT '',
                to_addr            TEXT    NOT NULL DEFAULT '',
                cc                 TEXT    NOT NULL DEFAULT '',
                bcc                TEXT    NOT NULL DEFAULT '',
                has_attachments    INTEGER NOT NULL DEFAULT 0,
                compose_json       TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS idx_outbox_created ON Outbox(created_ticks DESC);

            CREATE TABLE IF NOT EXISTS OutboxAttachment (
                outbox_id    TEXT    NOT NULL,
                ordinal      INTEGER NOT NULL,
                file_name    TEXT    NOT NULL DEFAULT '',
                content_type TEXT    NOT NULL DEFAULT 'application/octet-stream',
                size         INTEGER NOT NULL DEFAULT 0,
                content      BLOB    NOT NULL,
                content_id   TEXT    DEFAULT NULL,
                PRIMARY KEY (outbox_id, ordinal)
            );
            """;
        cmd.ExecuteNonQuery();

        // A picture in the body (#729) is a row with its Content-ID; an attachment has none.
        // After the CREATE so a fresh database is not asked to alter a table it lacks.
        RunMigration(conn, "ALTER TABLE OutboxAttachment ADD COLUMN content_id TEXT DEFAULT NULL;");

        RunDataMigrations(conn);

        // Raw RFC 5322 bytes of a POP3 message. Stored only when the message had attachments (#128)
        // until 0.8.47; stored for every POP3 message since, as the original Save writes (#728).
        // POP3 has no equivalent of IMAP's fetch-one-body-part, so an attachment has to come back out
        // of the message we already downloaded; keeping the bytes is what makes it openable later
        // without a second full download. NULL for every IMAP and Graph row, and for POP3 messages
        // with no attachments — which is why this is a nullable column on the existing detail table
        // rather than a table of its own: DeleteSummariesAsync already drops the MessageDetail row,
        // so the bytes cascade with the message instead of leaking.
        //
        // Deliberately AFTER RunDataMigrations, unlike the ALTERs above: the 1→2 migration rebuilds
        // MessageDetail by CREATE/INSERT/DROP/RENAME against a fixed column list, so a column added
        // before it would be dropped again and stay missing for the rest of the session.
        RunMigration(conn, "ALTER TABLE MessageDetail ADD COLUMN mime_bytes BLOB DEFAULT NULL;");

        // The sender's full address ("Kelly Ford <kelly@example.com>"), issue #636. The detail row
        // used to have no From column at all: LoadDetailAsync read it from MessageSummary.from_disp,
        // which holds the display name alone because that is what the message list's From column
        // wants. So the same message showed a full address when opened straight from IMAP and a bare
        // name when served from cache, and a reply composed from the cached copy addressed a name
        // with no mailbox behind it.
        //
        // Rows written before this column keep an empty string; LoadDetailAsync falls back to the
        // summary's from_disp and from_email for them (#803), and where the summary has no address
        // either, MainViewModel re-fetches from the server on open so the row repairs itself. AFTER RunDataMigrations for the same reason as mime_bytes above.
        RunMigration(conn, "ALTER TABLE MessageDetail ADD COLUMN from_addr TEXT NOT NULL DEFAULT '';");

        // Whether client rules have run on a cached message (#712). Being cached used to stand in for it: the
        // rules step treated any message the store already held as already processed. But several paths cache
        // mail without running rules — opening a folder, All Mail, All Inboxes, saved views — so a message one of
        // those cached first never had a rule run on it. UpsertSummariesAsync writes 0, waiting, for every message
        // it adds, and the rules step records 1 as it runs them. The default of 1 is what rows already here get
        // when the column is added, so upgrading never runs rules over mail that was already in the mailbox.
        //
        // AFTER RunDataMigrations for the same reason as mime_bytes above: the 1→2 migration rebuilds
        // MessageSummary against a fixed column list, which would drop a column added before it.
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN rules_applied INTEGER NOT NULL DEFAULT 1;");
        // Covers only the waiting rows, which settle within a sync or two, so it stays tiny while keeping the
        // "anything waiting in this folder?" check that every sync pass makes cheap on a folder of any size.
        RunMigration(conn, "CREATE INDEX IF NOT EXISTS idx_summary_rules_waiting ON MessageSummary(account_id, folder_name) WHERE rules_applied = 0;");

        // The sender's bare address (#803). from_disp holds the display name alone, which is what the list
        // shows, so rules, Find Mail From Contact, and search had no address to match on IMAP and POP3 rows. Rows
        // written before this column keep an empty string and are matched on from_disp, as before, until the
        // one-time backfill fills them in. AFTER RunDataMigrations for the same reason as mime_bytes above.
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN from_email TEXT NOT NULL DEFAULT '';");

        // The Cc line, for a rule's "Sent to" condition, which matches To or Cc as Outlook's does. Rows cached
        // before the column existed are filled once from any cached body (every POP3 message has one); the rest stay
        // empty until the summary is fetched again, which for an IMAP message already below the sync's high-water
        // mark means its folder or a view being opened. AFTER RunDataMigrations for the same reason as mime_bytes
        // above. The column and its backfill go in one transaction, so a backfill that fails or is cut short leaves
        // no column either and is tried again next launch.
        if (!ColumnExists(conn, "MessageSummary", "cc_addr"))
            AddCcColumn(conn);

        // Whether has_attachments has been decided (#931). IMAP summaries carried no attachment flag before then, so
        // the rows already here are unchecked (the default) until the one-time pass asks the server; every row a
        // summary writes from now on is checked. AFTER RunDataMigrations for the same reason as mime_bytes above.
        RunMigration(conn, "ALTER TABLE MessageSummary ADD COLUMN att_checked INTEGER NOT NULL DEFAULT 0;");
        RunMigration(conn, "CREATE INDEX IF NOT EXISTS idx_summary_att_unchecked ON MessageSummary(account_id, folder_name) WHERE att_checked = 0;");

        // For finding a message's other copies (#1385). AFTER RunDataMigrations, which rebuilds the table.
        RunMigration(conn, "CREATE INDEX IF NOT EXISTS idx_summary_message_id ON MessageSummary(account_id, internet_message_id);");

        // Where arriving mail begins, per folder (#712): the highest id and the newest date client rules have settled.
        // Kept apart from MessageSummary so it can't go backwards. A rule that moves mail out deletes those rows, and a
        // line worked out from the rows left would drop with them — for someone who files everything by rule, to
        // nothing — after which a message a view caches would read as older mail and its rules would never run.
        using (var watermark = conn.CreateCommand())
        {
            watermark.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='RulesWatermark';";
            var existed = Convert.ToInt64(watermark.ExecuteScalar()) > 0;
            watermark.CommandText = """
                CREATE TABLE IF NOT EXISTS RulesWatermark (
                    account_id     TEXT    NOT NULL,
                    folder_name    TEXT    NOT NULL,
                    max_numeric_id INTEGER NOT NULL,
                    max_date_ticks INTEGER NOT NULL,
                    PRIMARY KEY (account_id, folder_name)
                );
                """;
            watermark.ExecuteNonQuery();
            if (!existed)
            {
                // Everything cached before this version counts as done (rules_applied defaults to 1), so each folder's
                // line starts at the newest of it.
                watermark.CommandText = """
                    INSERT OR IGNORE INTO RulesWatermark(account_id, folder_name, max_numeric_id, max_date_ticks)
                    SELECT account_id, folder_name, MAX(CAST(unique_id AS INTEGER)), MAX(date_ticks)
                    FROM MessageSummary WHERE rules_applied = 1
                    GROUP BY account_id, folder_name;
                    """;
                watermark.ExecuteNonQuery();
            }
        }

        // Full-text search (#717). Last, after every table it indexes has its final shape: the 1→2 rebuild
        // above drops and recreates the message tables, which would take the index's triggers with them.
        InitializeSearchIndex(conn);
    }

    // SQLite's PRAGMA user_version stores a single integer per database. We use it as a
    // gate so data migrations run exactly once instead of on every startup — the to_addr
    // backfill in particular used to scan the whole MessageSummary table every launch.
    //
    // Migration numbering:
    //   0 → 1   to_addr backfill from MessageDetail
    //   1 → 2   unique_id INTEGER → TEXT (string MessageId); add DeltaToken table
    //   2 → 3   is_mailing_list backfill from to_addr patterns
    //   (no 3 → 4 data migration needed — CalendarEvent table + calendar_ics column
    //    added via CREATE TABLE IF NOT EXISTS / RunMigration; defaults are correct.
    //    Harvesting from existing calendar_ics rows happens on demand via CalendarService.RefreshAsync.)
    //   4 → 5   clear MessageSummary so the next sync backfills internet_message_id (issue #220
    //           duplicate-collapse). The Message-ID can't be reconstructed from cached rows, and
    //           the cache repopulates automatically on the next launch's sync. MessageDetail (bodies)
    //           is left intact — same key, still valid.
    //   (no 5 → 6 data migration: the Graph immutable-id cache rebuild (#366) is account-scoped, so
    //    it runs at the app layer against Graph accounts only — see ClearCachedMailAsync — not as a
    //    blanket DB wipe that would also drop IMAP bodies and break IMAP calendar-invite source links.)
    // Add new migrations as: if (version < 5) { ...; }
    private const int CurrentSchemaVersion = 5;

    private static void RunDataMigrations(SqliteConnection conn)
    {
        var version = GetUserVersion(conn);
        if (version >= CurrentSchemaVersion) return;

        if (version < 1)
        {
            using var backfillCmd = conn.CreateCommand();
            backfillCmd.CommandText = """
                UPDATE MessageSummary
                SET to_addr = COALESCE((
                    SELECT d.to_addr
                    FROM MessageDetail d
                    WHERE d.unique_id = MessageSummary.unique_id
                      AND d.account_id = MessageSummary.account_id
                      AND d.folder_name = MessageSummary.folder_name
                ), to_addr)
                WHERE to_addr = '';
                """;
            backfillCmd.ExecuteNonQuery();
        }

        if (version < 2)
        {
            // Convert unique_id from INTEGER to TEXT for both tables, and add the DeltaToken
            // table used by the Graph backend. Rebuild-and-rename is the standard SQLite idiom
            // for a column type change. Wrapped in a transaction: on failure the rollback leaves
            // the v1 schema intact (the mail.db.pre-v2 backup is the second safety net).
            using var tx = conn.BeginTransaction();
            using var migrateCmd = conn.CreateCommand();
            migrateCmd.Transaction = tx;
            migrateCmd.CommandText = """
                CREATE TABLE MessageSummary_v2 (
                    unique_id    TEXT    NOT NULL,
                    account_id   TEXT    NOT NULL,
                    folder_name  TEXT    NOT NULL,
                    from_disp    TEXT    NOT NULL DEFAULT '',
                    to_addr      TEXT    NOT NULL DEFAULT '',
                    subject      TEXT    NOT NULL DEFAULT '',
                    date_ticks   INTEGER NOT NULL,
                    is_read      INTEGER NOT NULL DEFAULT 0,
                    preview_text TEXT    NOT NULL DEFAULT '',
                    is_replied   INTEGER NOT NULL DEFAULT 0,
                    is_forwarded INTEGER NOT NULL DEFAULT 0,
                    has_attachments INTEGER NOT NULL DEFAULT 0,
                    is_mailing_list INTEGER NOT NULL DEFAULT 0,
                    flag_id      TEXT    DEFAULT NULL,
                    internet_message_id TEXT NOT NULL DEFAULT '',
                    PRIMARY KEY (unique_id, account_id, folder_name)
                );
                INSERT INTO MessageSummary_v2
                SELECT CAST(unique_id AS TEXT), account_id, folder_name, from_disp, to_addr,
                       subject, date_ticks, is_read, preview_text, is_replied, is_forwarded,
                       has_attachments, is_mailing_list, flag_id, internet_message_id
                FROM MessageSummary;
                DROP TABLE MessageSummary;
                ALTER TABLE MessageSummary_v2 RENAME TO MessageSummary;
                CREATE INDEX idx_summary_date ON MessageSummary(date_ticks DESC);

                CREATE TABLE MessageDetail_v2 (
                    unique_id   TEXT NOT NULL,
                    account_id  TEXT NOT NULL,
                    folder_name TEXT NOT NULL,
                    to_addr     TEXT NOT NULL DEFAULT '',
                    cc          TEXT NOT NULL DEFAULT '',
                    reply_to    TEXT NOT NULL DEFAULT '',
                    plain_body  TEXT NOT NULL DEFAULT '',
                    html_body   TEXT NOT NULL DEFAULT '',
                    attachments_json TEXT DEFAULT NULL,
                    calendar_ics TEXT DEFAULT NULL,
                    PRIMARY KEY (unique_id, account_id, folder_name)
                );
                INSERT INTO MessageDetail_v2
                SELECT CAST(unique_id AS TEXT), account_id, folder_name, to_addr, cc,
                       reply_to, plain_body, html_body, attachments_json, calendar_ics
                FROM MessageDetail;
                DROP TABLE MessageDetail;
                ALTER TABLE MessageDetail_v2 RENAME TO MessageDetail;

                CREATE TABLE DeltaToken (
                    account_id   TEXT NOT NULL,
                    folder_id    TEXT NOT NULL,
                    delta_token  TEXT NOT NULL,
                    updated_utc  INTEGER NOT NULL,
                    PRIMARY KEY (account_id, folder_id)
                );
                """;
            migrateCmd.ExecuteNonQuery();
            tx.Commit();
        }

        if (version < 3)
        {
            // Best-effort backfill: flag rows whose to_addr contains a recognisable
            // mailing-list domain. The IMAP List-Id header detection handles newly
            // synced messages; this covers rows already in the DB.
            using var mlCmd = conn.CreateCommand();
            mlCmd.CommandText = """
                UPDATE MessageSummary
                SET is_mailing_list = 1
                WHERE is_mailing_list = 0
                  AND (
                        to_addr LIKE '%.groups.io%'
                     OR to_addr LIKE '%freelists.org%'
                     OR to_addr LIKE '%@listserv.%'
                     OR to_addr LIKE '%@mailman.%'
                     OR to_addr LIKE '%yahoogroups.com%'
                     OR to_addr LIKE '%googlegroups.com%'
                  );
                """;
            mlCmd.ExecuteNonQuery();
        }

        if (version < 5)
        {
            // Purge cached summaries so the next sync repopulates internet_message_id, which
            // aggregate views need to collapse Gmail's per-folder duplicate copies (issue #220).
            using var clearCmd = conn.CreateCommand();
            clearCmd.CommandText = "DELETE FROM MessageSummary;";
            clearCmd.ExecuteNonQuery();
        }

        SetUserVersion(conn, CurrentSchemaVersion);
    }

    private static int GetUserVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar() ?? 0);
    }

    private static void SetUserVersion(SqliteConnection conn, int version)
    {
        using var cmd = conn.CreateCommand();
        // PRAGMA does not accept bound parameters; format the integer directly (safe — int).
        cmd.CommandText = $"PRAGMA user_version = {version};";
        cmd.ExecuteNonQuery();
    }

    private static void RunMigration(SqliteConnection conn, string sql)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        catch { /* column already exists — safe to ignore */ }
    }

    private static void AddCcColumn(SqliteConnection conn)
    {
        try
        {
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            // Only rows with a cached body that has a Cc are touched: every other row already holds the default ''.
            cmd.CommandText = """
                ALTER TABLE MessageSummary ADD COLUMN cc_addr TEXT NOT NULL DEFAULT '';
                UPDATE MessageSummary
                SET cc_addr = (
                    SELECT d.cc FROM MessageDetail d
                    WHERE d.unique_id = MessageSummary.unique_id
                      AND d.account_id = MessageSummary.account_id
                      AND d.folder_name = MessageSummary.folder_name)
                WHERE EXISTS (
                    SELECT 1 FROM MessageDetail d
                    WHERE d.unique_id = MessageSummary.unique_id
                      AND d.account_id = MessageSummary.account_id
                      AND d.folder_name = MessageSummary.folder_name
                      AND d.cc <> '');
                """;
            cmd.ExecuteNonQuery();
            tx.Commit();
        }
        catch (Exception ex)
        {
            // Rolled back: no column, so every SELECT naming cc_addr would fail. Say so loudly rather than limp on.
            LogService.Log("LocalStore: adding the cc_addr column failed", ex);
            throw;
        }
    }

    private static bool ColumnExists(SqliteConnection conn, string table, string column)
    {
        using var cmd = conn.CreateCommand();
        // table is a compile-time constant at every call site; PRAGMA takes no bound parameters.
        cmd.CommandText = $"PRAGMA table_info({table});";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public async Task UpsertSummariesAsync(IEnumerable<MailMessageSummary> summaries)
    {
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        // rules_applied: a message this adds waits for client rules (#712), whichever path is caching it; the
        // DO UPDATE below deliberately leaves it alone, so re-caching a message never makes it wait again.
        // has_attachments: written from the summary (every backend sets it; IMAP from BODYSTRUCTURE since #931) and never
        // cleared by a later summary once true, since the detail may have found attachments the summary didn't know
        // of. Rules test it on waiting mail read back from here, not only on mail a sync has in hand.
        cmd.CommandText = """
            INSERT INTO MessageSummary(unique_id, account_id, folder_name, from_disp, from_email, to_addr, cc_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, is_mailing_list, flag_id, internet_message_id, has_attachments, rules_applied, att_checked)
            VALUES($uid, $aid, $fn, $from, $fromEmail, $to, $cc, $subj, $dt, $read, $preview, $replied, $forwarded, $ml, $flag_id, $imid, $att, 0, $attKnown)
            ON CONFLICT(unique_id, account_id, folder_name) DO UPDATE SET
                from_disp       = excluded.from_disp,
                from_email      = CASE WHEN excluded.from_email = '' THEN from_email ELSE excluded.from_email END,
                to_addr         = excluded.to_addr,
                cc_addr         = CASE WHEN excluded.cc_addr = '' THEN cc_addr ELSE excluded.cc_addr END,
                subject         = excluded.subject,
                date_ticks      = excluded.date_ticks,
                is_read         = excluded.is_read,
                is_replied      = excluded.is_replied,
                is_forwarded    = excluded.is_forwarded,
                is_mailing_list = excluded.is_mailing_list,
                has_attachments = MAX(has_attachments, excluded.has_attachments),
                att_checked     = MAX(att_checked, excluded.att_checked),
                internet_message_id = CASE WHEN excluded.internet_message_id = '' THEN internet_message_id ELSE excluded.internet_message_id END,
                preview_text    = CASE WHEN excluded.preview_text = '' THEN preview_text ELSE excluded.preview_text END,
                flag_id         = CASE
                    WHEN excluded.flag_id IS NULL THEN NULL
                    WHEN flag_id IS NULL           THEN excluded.flag_id
                    ELSE                                flag_id
                    END;
            """;
            // flag_id reconciliation on DO UPDATE (§9.3):
            //   server unflagged (excluded.flag_id NULL)  → clear any local flag (external unflag)
            //   server flagged, no local flag             → apply built-in default flag id
            //   server flagged, local named flag present  → preserve the user's named flag
        var pUid       = cmd.Parameters.Add("$uid",       SqliteType.Text);
        var pAid       = cmd.Parameters.Add("$aid",       SqliteType.Text);
        var pFn        = cmd.Parameters.Add("$fn",        SqliteType.Text);
        var pFrom      = cmd.Parameters.Add("$from",      SqliteType.Text);
        var pFromEmail = cmd.Parameters.Add("$fromEmail", SqliteType.Text);
        var pTo        = cmd.Parameters.Add("$to",        SqliteType.Text);
        var pCc        = cmd.Parameters.Add("$cc",        SqliteType.Text);
        var pSubj      = cmd.Parameters.Add("$subj",      SqliteType.Text);
        var pDt        = cmd.Parameters.Add("$dt",        SqliteType.Integer);
        var pRead      = cmd.Parameters.Add("$read",      SqliteType.Integer);
        var pPreview   = cmd.Parameters.Add("$preview",   SqliteType.Text);
        var pReplied   = cmd.Parameters.Add("$replied",   SqliteType.Integer);
        var pForwarded = cmd.Parameters.Add("$forwarded", SqliteType.Integer);
        var pMl        = cmd.Parameters.Add("$ml",        SqliteType.Integer);
        var pFlagId    = cmd.Parameters.Add("$flag_id",   SqliteType.Text);
        var pImid      = cmd.Parameters.Add("$imid",      SqliteType.Text);
        var pAtt       = cmd.Parameters.Add("$att",       SqliteType.Integer);
        var pAttKnown  = cmd.Parameters.Add("$attKnown",  SqliteType.Integer);

        foreach (var s in summaries)
        {
            pUid.Value       = s.MessageId;
            pAid.Value       = s.AccountId.ToString();
            pFn.Value        = s.FolderName;
            pFrom.Value      = s.From;
            pFromEmail.Value = s.FromEmail ?? string.Empty;
            pTo.Value        = s.To;
            pCc.Value        = s.Cc ?? string.Empty;
            pSubj.Value      = s.Subject;
            pDt.Value        = s.Date.UtcTicks;
            pRead.Value      = s.IsRead          ? 1 : 0;
            pPreview.Value   = s.Preview;
            pReplied.Value   = s.IsReplied        ? 1 : 0;
            pForwarded.Value = s.IsForwarded      ? 1 : 0;
            pMl.Value        = s.IsMailingList    ? 1 : 0;
            pFlagId.Value    = s.IsServerFlagged
                ? (object)FlagDefinition.BuiltInFlagId.ToString()
                : DBNull.Value;
            pImid.Value      = s.InternetMessageId ?? string.Empty;
            pAtt.Value       = s.HasAttachments   ? 1 : 0;
            pAttKnown.Value  = s.AttachmentsKnown ? 1 : 0;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        KickSearchIndexer();
    }

    public async Task<List<MailMessageSummary>> LoadAllSummariesAsync()
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
            "FROM MessageSummary ORDER BY date_ticks DESC;";
        return await ReadSummariesAsync(cmd);
    }

    public async Task<List<MailMessageSummary>> LoadAllSummariesAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
            "FROM MessageSummary WHERE account_id=$aid ORDER BY date_ticks DESC;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        return await ReadSummariesAsync(cmd);
    }

    public async Task<List<MailMessageSummary>> LoadCopiesAsync(
        Guid accountId, IReadOnlyCollection<string> internetMessageIds)
    {
        var copies = new List<MailMessageSummary>();
        if (internetMessageIds.Count == 0) return copies;
        await using var conn = await OpenAsync();
        foreach (var chunk in internetMessageIds.Distinct(StringComparer.Ordinal).Chunk(500))
        {
            await using var cmd = conn.CreateCommand();
            var names = chunk.Select((_, i) => $"$m{i}").ToList();
#pragma warning disable CA2100 // the text varies only in how many numbered parameters it lists
            cmd.CommandText =
                "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
                $"FROM MessageSummary WHERE account_id=$aid AND internet_message_id IN ({string.Join(",", names)});";
#pragma warning restore CA2100
            cmd.Parameters.AddWithValue("$aid", accountId.ToString());
            for (var i = 0; i < chunk.Length; i++) cmd.Parameters.AddWithValue(names[i], chunk[i]);
            copies.AddRange(await ReadSummariesAsync(cmd));
        }
        return copies;
    }

    public async Task<List<MailMessageSummary>> LoadFolderSummariesAsync(Guid accountId, string folderName, int? limit = null)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
            "FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn ORDER BY date_ticks DESC" +
            (limit.HasValue ? " LIMIT $limit;" : ";");
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        if (limit.HasValue)
            cmd.Parameters.AddWithValue("$limit", Math.Max(0, limit.Value));
        return await ReadSummariesAsync(cmd);
    }

    public async Task<List<MailMessageSummary>> LoadFolderSummariesSinceAsync(
        Guid accountId, string folderName, DateTimeOffset since)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
            "FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn AND date_ticks>=$since ORDER BY date_ticks DESC;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        // date_ticks is written as Date.UtcTicks, so the bound value has to be UtcTicks too — a
        // local-offset DateTimeOffset compared as raw Ticks is off by the offset.
        cmd.Parameters.AddWithValue("$since", since.UtcTicks);
        return await ReadSummariesAsync(cmd);
    }

    public async Task<bool> HasSummariesMissingRecipientsAsync()
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM MessageSummary WHERE to_addr = '' LIMIT 1);";
        var result = await cmd.ExecuteScalarAsync();
        return result is long value && value != 0;
    }

    public async Task DeleteSummariesAsync(Guid accountId, string folderName, IEnumerable<string> messageIds)
    {
        // Chunk so the IN list stays well under SQLite's compiled-parameter limit (~999).
        // Two round-trips per chunk regardless of size beats 2N round-trips for the old loop.
        const int chunkSize = 500;
        var ids = messageIds as IList<string> ?? messageIds.ToList();
        if (ids.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        for (int offset = 0; offset < ids.Count; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, ids.Count - offset);
            // Build "$u0,$u1,..." once for this chunk.
            var placeholders = string.Join(',', Enumerable.Range(0, count).Select(i => $"$u{i}"));
            await using var cmd = conn.CreateCommand();
            // Also clear source links in CalendarEvent for any deleted message that was
            // an invite source.  Cleared rather than deleted because the event itself
            // (the user's acceptance, the meeting time) should stay visible in the
            // calendar even after the original invite email is purged from the cache.
            cmd.CommandText =
                $"DELETE FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn AND unique_id IN ({placeholders});" +
                $"DELETE FROM MessageDetail  WHERE account_id=$aid AND folder_name=$fn AND unique_id IN ({placeholders});" +
                $"UPDATE CalendarEvent SET source_message_id='', source_folder='' WHERE account_id=$aid AND source_folder=$fn AND source_message_id IN ({placeholders});";
            cmd.Parameters.AddWithValue("$aid", accountId.ToString());
            cmd.Parameters.AddWithValue("$fn",  folderName);
            for (int i = 0; i < count; i++)
                cmd.Parameters.AddWithValue($"$u{i}", ids[offset + i]);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task DeleteAccountDataAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var tx   = await conn.BeginTransactionAsync();
        await using var cmd  = conn.CreateCommand();
        cmd.CommandText =
            SearchIndexAccountPurgeSql +
            "DELETE FROM MessageDetail     WHERE account_id = $aid;" +
            "DELETE FROM MessageSummary    WHERE account_id = $aid;" +
            "DELETE FROM CalendarEvent     WHERE account_id = $aid;" +
            "DELETE FROM Folder            WHERE account_id = $aid;" +
            "DELETE FROM Pop3CollectedUidl WHERE account_id = $aid;" +
            "DELETE FROM Pop3LocalFolder   WHERE account_id = $aid;" +
            "DELETE FROM RulesWatermark    WHERE account_id = $aid;" +
            "DELETE FROM CalendarSource    WHERE account_id = $aid;" +
            "DELETE FROM OutboxAttachment WHERE outbox_id IN (SELECT id FROM Outbox WHERE account_id = $aid);" +
            "DELETE FROM Outbox            WHERE account_id = $aid;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    /// <summary>
    /// Clears cached mail (summaries, bodies, delta cursors) for the given accounts only — used for
    /// the one-time Graph immutable-id rebuild (#366). Scoped to Graph accounts by the caller so IMAP
    /// bodies (and the IMAP calendar-invite source links that depend on them) are left intact.
    /// Calendar events are NOT touched. No-op for an empty set.
    /// <para>The accounts' rules arrival lines go too (#712). Every caller also seeds a rebuild baseline, which keeps rules
    /// off the re-fetched mail until the full sync has settled it and drawn the line again from the mail the account now
    /// has. A line kept across the wipe could be wrong for good: an IMAP account's dates come from Date headers, which
    /// can be set in the future, and after a conversion to Microsoft 365 no arrival would reach such a line.</para>
    /// </summary>
    public async Task ClearCachedMailAsync(IEnumerable<Guid> accountIds)
    {
        var ids = accountIds?.ToList() ?? [];
        if (ids.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx   = await conn.BeginTransactionAsync();
        foreach (var id in ids)
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText =
                SearchIndexAccountPurgeSql +
                "DELETE FROM MessageDetail  WHERE account_id = $aid;" +
                "DELETE FROM MessageSummary WHERE account_id = $aid;" +
                "DELETE FROM DeltaToken     WHERE account_id = $aid;" +
                "DELETE FROM RulesWatermark WHERE account_id = $aid;";
            cmd.Parameters.AddWithValue("$aid", id.ToString());
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<int> ForgetLegacyCharsetBodiesAsync(IEnumerable<Guid> accountIds, bool onlySureMarks = false)
    {
        var ids = accountIds?.ToList() ?? [];
        if (ids.Count == 0) return 0;

        await using var conn = await OpenAsync();
        int dropped = 0;
        foreach (var id in ids)
        {
            // Read first and test each body once in C#: SQL pattern matching over every cached body was
            // measured at about 1.4 ms a body. Only the keys are kept. The read is outside the write's
            // transaction, and sync or an open may rewrite a row in between; the worst outcome is one more
            // download or one blank preview line, so the race is left alone.
            var bodies = new List<(string Uid, string Folder)>();
            var kept = new HashSet<(string Uid, string Folder)>();
            await using (var read = conn.CreateCommand())
            {
                read.CommandText =
                    "SELECT unique_id, folder_name, plain_body, html_body, calendar_ics FROM MessageDetail " +
                    "WHERE account_id = $aid;";
                read.Parameters.AddWithValue("$aid", id.ToString());
                await using var r = await read.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    var plain = r.IsDBNull(2) ? string.Empty : r.GetString(2);
                    var html  = r.IsDBNull(3) ? string.Empty : r.GetString(3);
                    var key = (r.GetString(0), r.GetString(1));
                    // A body that backs a calendar invite is never dropped (the invite's source link needs it).
                    var invite = !r.IsDBNull(4) && r.GetString(4).Length > 0;
                    var misdecoded = onlySureMarks
                        ? LegacyCharsetCacheRepair.HasSureMark(plain) || LegacyCharsetCacheRepair.HasSureMark(html)
                        : LegacyCharsetCacheRepair.LooksMisdecoded(plain, html);
                    if (!invite && misdecoded) bodies.Add(key);
                    else kept.Add(key);
                }
            }

            // A cleared preview is rebuilt only when the list shows it empty and the message is opened in the
            // reading pane or a tab, so clearing one can cost the list that line for a while (#1338).
            // It is cleared when its body is dropped and the preview may come from the same decode, or when it
            // has a sure mark of the bad decode. The preview of a message with no cached body is otherwise left
            // alone: most are correct Western text, and blanking them all would empty much of the list.
            var dropping = bodies.ToHashSet();
            var previews = new List<(string Uid, string Folder)>();
            await using (var read = conn.CreateCommand())
            {
                read.CommandText = "SELECT unique_id, folder_name, preview_text FROM MessageSummary WHERE account_id = $aid;";
                read.Parameters.AddWithValue("$aid", id.ToString());
                await using var r = await read.ExecuteReaderAsync();
                while (await r.ReadAsync())
                {
                    var key = (r.GetString(0), r.GetString(1));
                    if (r.IsDBNull(2) || kept.Contains(key)) continue;
                    var preview = r.GetString(2);
                    if (LegacyCharsetCacheRepair.HasSureMark(preview)
                        || (!onlySureMarks && dropping.Contains(key) && LegacyCharsetCacheRepair.MayBeLatin1Decoded(preview)))
                        previews.Add(key);
                }
            }
            if (previews.Count == 0 && bodies.Count == 0) continue;

            // One short transaction per account, so sync isn't held off for long. The search index's delete trigger follows the rows.
            await using var tx = await conn.BeginTransactionAsync();
            await using (var clear = conn.CreateCommand())
            {
                clear.Transaction = (SqliteTransaction)tx;
                clear.CommandText = "UPDATE MessageSummary SET preview_text = '' WHERE account_id = $aid AND unique_id = $uid AND folder_name = $fn;";
                var aid = clear.Parameters.AddWithValue("$aid", id.ToString());
                var uid = clear.Parameters.Add("$uid", SqliteType.Text);
                var fn  = clear.Parameters.Add("$fn", SqliteType.Text);
                foreach (var (u, f) in previews) { uid.Value = u; fn.Value = f; await clear.ExecuteNonQueryAsync(); }
            }
            await using (var drop = conn.CreateCommand())
            {
                drop.Transaction = (SqliteTransaction)tx;
                drop.CommandText = "DELETE FROM MessageDetail WHERE account_id = $aid AND unique_id = $uid AND folder_name = $fn;";
                drop.Parameters.AddWithValue("$aid", id.ToString());
                var uid = drop.Parameters.Add("$uid", SqliteType.Text);
                var fn  = drop.Parameters.Add("$fn", SqliteType.Text);
                foreach (var (u, f) in bodies) { uid.Value = u; fn.Value = f; dropped += await drop.ExecuteNonQueryAsync(); }
            }
            await tx.CommitAsync();
        }
        return dropped;
    }

    // ── Folders (#516) ───────────────────────────────────────────────────────────

    public async Task SaveFoldersAsync(Guid accountId, IReadOnlyList<MailFolderModel> folders)
    {
        // Replace-all for this account, in one transaction: a folder deleted or renamed on the
        // server must disappear locally, and an upsert alone would leave the old row behind.
        // Other accounts are untouched, so a partial connect only refreshes what it reached.
        await using var conn = await OpenAsync();
        await using var tx   = await conn.BeginTransactionAsync();

        await using (var del = conn.CreateCommand())
        {
            del.CommandText = "DELETE FROM Folder WHERE account_id = $aid;";
            del.Parameters.AddWithValue("$aid", accountId.ToString());
            await del.ExecuteNonQueryAsync();
        }

        await using (var ins = conn.CreateCommand())
        {
            ins.CommandText = """
                INSERT OR REPLACE INTO Folder
                    (account_id, full_name, display_name, parent_id, kind,
                     exclude_from_all_mail, unread_count, message_count, sort_order, own_standard)
                VALUES ($aid, $fn, $dn, $pid, $kind, $excl, $unread, $total, $ord, $own);
                """;
            var pFn    = ins.Parameters.Add("$fn",     Microsoft.Data.Sqlite.SqliteType.Text);
            var pDn    = ins.Parameters.Add("$dn",     Microsoft.Data.Sqlite.SqliteType.Text);
            var pPid   = ins.Parameters.Add("$pid",    Microsoft.Data.Sqlite.SqliteType.Text);
            var pKind  = ins.Parameters.Add("$kind",   Microsoft.Data.Sqlite.SqliteType.Integer);
            var pExcl  = ins.Parameters.Add("$excl",   Microsoft.Data.Sqlite.SqliteType.Integer);
            var pUnr   = ins.Parameters.Add("$unread", Microsoft.Data.Sqlite.SqliteType.Integer);
            var pTot   = ins.Parameters.Add("$total",  Microsoft.Data.Sqlite.SqliteType.Integer);
            var pOrd   = ins.Parameters.Add("$ord",    Microsoft.Data.Sqlite.SqliteType.Integer);
            var pOwn   = ins.Parameters.Add("$own",    Microsoft.Data.Sqlite.SqliteType.Integer);
            ins.Parameters.AddWithValue("$aid", accountId.ToString());

            var order = 0;
            foreach (var f in folders)
            {
                // Header rows are synthesized for display and carry no server folder.
                if (f.IsHeader || string.IsNullOrEmpty(f.FullName)) continue;

                pFn.Value   = f.FullName;
                pDn.Value   = f.DisplayName ?? string.Empty;
                pPid.Value  = (object?)f.ParentId ?? DBNull.Value;
                pKind.Value = (int)f.Kind;
                pExcl.Value = f.ExcludeFromAllMail ? 1 : 0;
                pUnr.Value  = f.UnreadCount;
                pTot.Value  = f.MessageCount;
                pOrd.Value  = order++;
                pOwn.Value  = f.IsOwnStandard is { } isOwn ? (isOwn ? 1 : 0) : DBNull.Value;
                await ins.ExecuteNonQueryAsync();
            }
        }

        await tx.CommitAsync();
    }

    public async Task<Dictionary<Guid, List<MailFolderModel>>> LoadFoldersAsync()
    {
        var result = new Dictionary<Guid, List<MailFolderModel>>();
        await using var conn = await OpenAsync();
        await using var cmd  = conn.CreateCommand();
        cmd.CommandText = """
            SELECT account_id, full_name, display_name, parent_id, kind,
                   exclude_from_all_mail, unread_count, message_count, own_standard
            FROM Folder
            ORDER BY account_id, sort_order;
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            // A row whose account_id no longer parses is unusable; skip rather than throw and
            // lose every other account's folders on one bad value.
            if (!Guid.TryParse(r.GetString(0), out var accountId)) continue;

            if (!result.TryGetValue(accountId, out var list))
                result[accountId] = list = [];

            list.Add(new MailFolderModel
            {
                AccountId          = accountId,
                FullName           = r.GetString(1),
                DisplayName        = r.GetString(2),
                ParentId           = r.IsDBNull(3) ? null : r.GetString(3),
                Kind               = (SpecialFolderKind)r.GetInt32(4),
                ExcludeFromAllMail = r.GetInt32(5) != 0,
                UnreadCount        = r.GetInt32(6),
                MessageCount       = r.GetInt32(7),
                IsOwnStandard      = r.IsDBNull(8) ? null : r.GetInt32(8) != 0,
            });
        }
        return result;
    }

    public async Task PurgeFoldersForUnknownAccountsAsync(IReadOnlyCollection<Guid> knownAccountIds)
    {
        await using var conn = await OpenAsync();

        // Unlike calendar events there is no Guid.Empty "local" bucket to preserve — every folder
        // belongs to a real account, so an unrecognised id is always an orphan.
        var keep = new HashSet<string>(knownAccountIds.Select(id => id.ToString()),
                                       StringComparer.OrdinalIgnoreCase);

        var present = new List<string>();
        await using (var q = conn.CreateCommand())
        {
            q.CommandText = "SELECT DISTINCT account_id FROM Folder;";
            await using var r = await q.ExecuteReaderAsync();
            while (await r.ReadAsync()) present.Add(r.GetString(0));
        }

        var orphans = present.Where(a => !keep.Contains(a)).ToList();
        if (orphans.Count == 0) return;

        await using var del = conn.CreateCommand();
        del.CommandText = "DELETE FROM Folder WHERE account_id = $aid;";
        var p = del.CreateParameter();
        p.ParameterName = "$aid";
        del.Parameters.Add(p);
        foreach (var orphan in orphans)
        {
            p.Value = orphan;
            await del.ExecuteNonQueryAsync();
        }
        LogService.Log($"LocalStoreService: purged folders for {orphans.Count} unknown account(s).");
    }

    /// <summary>
    /// Deletes calendar events whose <c>account_id</c> is not among <paramref name="knownAccountIds"/> —
    /// orphans left behind when an account is removed and re-added (the re-added account gets a new id,
    /// so the old id's events linger and show as duplicates), or after a cache rebuild. Local events
    /// (<see cref="Guid.Empty"/>) are always kept. No-op when there are no orphans.
    /// </summary>
    public async Task PurgeCalendarEventsForUnknownAccountsAsync(IReadOnlyCollection<Guid> knownAccountIds)
    {
        await using var conn = await OpenAsync();

        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Guid.Empty.ToString() };
        foreach (var id in knownAccountIds) keep.Add(id.ToString());

        var present = new List<string>();
        await using (var q = conn.CreateCommand())
        {
            q.CommandText = "SELECT DISTINCT account_id FROM CalendarEvent;";
            await using var r = await q.ExecuteReaderAsync();
            while (await r.ReadAsync()) present.Add(r.GetString(0));
        }

        var orphans = present.Where(a => !keep.Contains(a)).ToList();
        if (orphans.Count == 0) return;

        await using var del = conn.CreateCommand();
        del.CommandText = "DELETE FROM CalendarEvent WHERE account_id = $aid;";
        var p = del.CreateParameter();
        p.ParameterName = "$aid";
        del.Parameters.Add(p);
        foreach (var orphan in orphans)
        {
            p.Value = orphan;
            await del.ExecuteNonQueryAsync();
        }
        LogService.Log($"LocalStoreService: purged calendar events for {orphans.Count} unknown account(s).");
    }

    public async Task UpdateIsReadAsync(Guid accountId, string folderName, string messageId, bool isRead)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE MessageSummary SET is_read=$read " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$read", isRead ? 1 : 0);
        cmd.Parameters.AddWithValue("$uid",  messageId);
        cmd.Parameters.AddWithValue("$aid",  accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",   folderName);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateIsReadBatchAsync(IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items, bool isRead)
    {
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
        cmd.CommandText =
            "UPDATE MessageSummary SET is_read=$read " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        var pRead = cmd.Parameters.Add("$read", Microsoft.Data.Sqlite.SqliteType.Integer);
        var pUid  = cmd.Parameters.Add("$uid",  Microsoft.Data.Sqlite.SqliteType.Text);
        var pAid  = cmd.Parameters.Add("$aid",  Microsoft.Data.Sqlite.SqliteType.Text);
        var pFn   = cmd.Parameters.Add("$fn",   Microsoft.Data.Sqlite.SqliteType.Text);
        pRead.Value = isRead ? 1 : 0;
        foreach (var (accountId, folderName, messageId) in items)
        {
            pUid.Value = messageId;
            pAid.Value = accountId.ToString();
            pFn.Value  = folderName;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task UpdateFlagIdAsync(Guid accountId, string folderName, string messageId, string? flagId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE MessageSummary SET flag_id=$fid " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$fid", (object?)flagId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uid", messageId);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateFlagIdBatchAsync(
        IEnumerable<(Guid AccountId, string FolderName, string MessageId)> items,
        string? flagId)
    {
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
        cmd.CommandText =
            "UPDATE MessageSummary SET flag_id=$fid " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        var pFid = cmd.Parameters.Add("$fid", SqliteType.Text);
        var pUid = cmd.Parameters.Add("$uid", SqliteType.Text);
        var pAid = cmd.Parameters.Add("$aid", SqliteType.Text);
        var pFn  = cmd.Parameters.Add("$fn",  SqliteType.Text);
        pFid.Value = (object?)flagId ?? DBNull.Value;
        foreach (var (accountId, folderName, messageId) in items)
        {
            pUid.Value = messageId;
            pAid.Value = accountId.ToString();
            pFn.Value  = folderName;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task UpdatePreviewAsync(Guid accountId, string folderName, string messageId, string preview)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE MessageSummary SET preview_text=$preview " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$preview", preview);
        cmd.Parameters.AddWithValue("$uid",     messageId);
        cmd.Parameters.AddWithValue("$aid",     accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",      folderName);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdatePreviewsBatchAsync(
        Guid accountId, string folderName, IEnumerable<(string MessageId, string Preview)> updates)
    {
        var list = updates as IList<(string, string)> ?? updates.ToList();
        if (list.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx   = await conn.BeginTransactionAsync();
        await using var cmd  = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE MessageSummary SET preview_text=$preview " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        var pPrev = cmd.Parameters.Add("$preview", SqliteType.Text);
        var pUid  = cmd.Parameters.Add("$uid",     SqliteType.Text);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);

        foreach (var (messageId, preview) in list)
        {
            pPrev.Value = preview;
            pUid.Value  = messageId;
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    public async Task UpsertDetailAsync(MailMessageDetail detail)
    {
        var attJson = detail.Attachments.Count > 0
            ? JsonSerializer.Serialize(detail.Attachments.Select(a => new { a.FileName, a.ContentType, a.FileSize, a.PartSpecifier }))
            : null;

        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO MessageDetail(unique_id, account_id, folder_name, from_addr, to_addr, cc, reply_to, plain_body, html_body, attachments_json, calendar_ics)
            VALUES($uid, $aid, $fn, $from, $to, $cc, $rt, $plain, $html, $attjson, $ics)
            ON CONFLICT(unique_id, account_id, folder_name) DO UPDATE SET
                from_addr        = excluded.from_addr,
                to_addr          = excluded.to_addr,
                cc               = excluded.cc,
                reply_to         = excluded.reply_to,
                plain_body       = excluded.plain_body,
                html_body        = excluded.html_body,
                attachments_json = excluded.attachments_json,
                calendar_ics     = excluded.calendar_ics;
            """;
        cmd.Parameters.AddWithValue("$uid",    detail.MessageId);
        cmd.Parameters.AddWithValue("$aid",    detail.AccountId.ToString());
        cmd.Parameters.AddWithValue("$fn",     detail.FolderName);
        cmd.Parameters.AddWithValue("$from",   detail.From);
        cmd.Parameters.AddWithValue("$to",     detail.To);
        cmd.Parameters.AddWithValue("$cc",     detail.Cc);
        cmd.Parameters.AddWithValue("$rt",     detail.ReplyTo);
        cmd.Parameters.AddWithValue("$plain",  detail.PlainTextBody);
        cmd.Parameters.AddWithValue("$html",   detail.HtmlBody);
        cmd.Parameters.AddWithValue("$attjson", (object?)attJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ics",    (object?)detail.CalendarIcs ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();

        // Update the summary's has_attachments flag
        await using var cmd2 = conn.CreateCommand();
        cmd2.CommandText =
            "UPDATE MessageSummary SET has_attachments=$ha " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd2.Parameters.AddWithValue("$ha",  detail.Attachments.Count > 0 ? 1 : 0);
        cmd2.Parameters.AddWithValue("$uid", detail.MessageId);
        cmd2.Parameters.AddWithValue("$aid", detail.AccountId.ToString());
        cmd2.Parameters.AddWithValue("$fn",  detail.FolderName);
        await cmd2.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        KickSearchIndexer();
    }

    public async Task<MailMessageDetail?> LoadDetailAsync(Guid accountId, string folderName, string messageId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        // LEFT JOIN so the detail can be loaded even when the MessageSummary row is
        // missing (e.g. the message was purged from the sync range or deleted from the
        // server, but the cached body + calendar ICS remain). Without this, opening a
        // calendar event's source invite fails with "message not found" because the
        // INNER JOIN returns nothing.
        cmd.CommandText = """
            SELECT d.to_addr, d.cc, d.reply_to, d.plain_body, d.html_body,
                   s.from_disp, s.subject, s.date_ticks, s.is_read, d.attachments_json, d.calendar_ics,
                   s.internet_message_id, d.from_addr, s.from_email
            FROM MessageDetail d
            LEFT JOIN MessageSummary s USING (unique_id, account_id, folder_name)
            WHERE d.unique_id=$uid AND d.account_id=$aid AND d.folder_name=$fn;
            """;
        cmd.Parameters.AddWithValue("$uid", messageId);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);

        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return null;

        List<AttachmentModel> attachments = [];
        if (!r.IsDBNull(9))
        {
            var json = r.GetString(9);
            try
            {
                var metas = JsonSerializer.Deserialize<List<AttachmentMeta>>(json);
                if (metas != null)
                    attachments = metas.Select(m => new AttachmentModel
                    {
                        FileName      = m.FileName,
                        ContentType   = m.ContentType,
                        FileSize      = m.FileSize,
                        PartSpecifier = m.PartSpecifier,
                    }).ToList();
            }
            catch { /* corrupt json — ignore */ }
        }

        var calendarIcs = r.IsDBNull(10) ? string.Empty : r.GetString(10);

        return new MailMessageDetail
        {
            MessageId     = messageId,
            AccountId     = accountId,
            FolderName    = folderName,
            To            = r.GetString(0),
            Cc            = r.GetString(1),
            ReplyTo       = r.GetString(2),
            PlainTextBody = r.GetString(3),
            HtmlBody      = r.GetString(4),
            // The detail's own full address where the row has one. A detail written before from_addr existed
            // (issue #636) has none, so it takes the summary's name and address together (#803): from_disp alone
            // is the display name, and since the backfill splits an older Graph row's "Name <address>" into
            // from_disp and from_email, reading from_disp alone would lose an address that row used to give —
            // and offline, a reply would be addressed to a bare name (review of #806). Built as a header, so a
            // "Last, First" name is quoted rather than read as two addresses. With no address on the summary
            // either, the name alone; MainViewModel then re-fetches on open, so the row repairs itself.
            From          = FirstNonEmpty(r.IsDBNull(12) ? null : r.GetString(12),
                                          AddressListFormat.Mailbox(
                                              r.IsDBNull(5)  ? null : r.GetString(5),
                                              r.IsDBNull(13) ? null : r.GetString(13))),
            Subject       = r.IsDBNull(6) ? MailSubject.Placeholder : r.GetString(6),
            Date          = r.IsDBNull(7) ? DateTimeOffset.MinValue : new DateTimeOffset(r.GetInt64(7), TimeSpan.Zero),
            IsRead        = !r.IsDBNull(8) && r.GetInt64(8) != 0,
            // Carried from the summary row so a reply composed from a cached message still threads:
            // ComposeViewModel puts this in In-Reply-To, and until now a cache-served open handed it
            // an empty string. POP3 makes that permanent rather than incidental — the cache is the
            // only copy, so there is no server fetch that would fill it in later.
            InternetMessageId = r.IsDBNull(11) ? string.Empty : r.GetString(11),
            Attachments   = attachments,
            CalendarIcs   = calendarIcs,
            CalendarInvite = string.IsNullOrWhiteSpace(calendarIcs) ? null : IcsModel.Parse(calendarIcs),
        };
    }

    private static string FirstNonEmpty(string? preferred, string? fallback) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred
        : !string.IsNullOrWhiteSpace(fallback) ? fallback
        : string.Empty;

    /// <summary>
    /// Stores (or clears, when <paramref name="mimeBytes"/> is null) the raw message bytes on an
    /// existing MessageDetail row. Only <c>Pop3MailService</c> calls this, and only after
    /// <see cref="UpsertDetailAsync"/> has created the row — an UPDATE against a missing row is a
    /// silent no-op, which is the right outcome for a message that is no longer cached.
    /// </summary>
    public async Task StoreMimeBytesAsync(Guid accountId, string folderName, string messageId, byte[]? mimeBytes)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE MessageDetail SET mime_bytes=$bytes " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$bytes", (object?)mimeBytes ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$uid",   messageId);
        cmd.Parameters.AddWithValue("$aid",   accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",    folderName);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Returns the raw message bytes previously stored by <see cref="StoreMimeBytesAsync"/>, or null
    /// when none were stored (every IMAP/Graph message, and POP3 messages collected before 0.8.47
    /// that had no attachments).
    /// </summary>
    public async Task<byte[]?> LoadMimeBytesAsync(Guid accountId, string folderName, string messageId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT mime_bytes FROM MessageDetail " +
            "WHERE unique_id=$uid AND account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$uid", messageId);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        var result = await cmd.ExecuteScalarAsync();
        return result as byte[];
    }

    public async Task<HashSet<string>> GetAllMessageIdsAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        var result = new HashSet<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result.Add(r.GetString(0));
        return result;
    }

    public async Task<HashSet<string>> LoadPop3CollectedUidlsAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT uidl FROM Pop3CollectedUidl WHERE account_id=$aid;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        var result = new HashSet<string>(StringComparer.Ordinal);
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result.Add(r.GetString(0));
        return result;
    }

    public async Task<List<Pop3LocalFolder>> LoadPop3LocalFoldersAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, display_name, parent_id FROM Pop3LocalFolder WHERE account_id=$aid;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        var result = new List<Pop3LocalFolder>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result.Add(new Pop3LocalFolder(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)));
        return result;
    }

    public async Task SavePop3LocalFolderAsync(Guid accountId, Pop3LocalFolder folder)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT OR REPLACE INTO Pop3LocalFolder (account_id, id, display_name, parent_id) " +
            "VALUES ($aid, $id, $name, $pid);";
        cmd.Parameters.AddWithValue("$aid",  accountId.ToString());
        cmd.Parameters.AddWithValue("$id",   folder.Id);
        cmd.Parameters.AddWithValue("$name", folder.DisplayName);
        cmd.Parameters.AddWithValue("$pid",  (object?)folder.ParentId ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeletePop3LocalFoldersAsync(Guid accountId, IEnumerable<string> folderIds, string refileTo)
    {
        var list = folderIds as IReadOnlyList<string> ?? folderIds.ToList();
        if (list.Count == 0) return;

        // One transaction, and refiled by folder rather than by a list of ids read beforehand: a
        // message filed into one of these folders at any moment up to the commit goes with the rest,
        // so nothing can end up filed under a folder that no longer exists. The statements are
        // RefileMessagesAsync's, for the same reasons — UPDATE OR REPLACE for an id already in the
        // destination, and the CalendarEvent leg so an invite's back-link follows its message.
        await using var conn = await OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE OR REPLACE MessageSummary SET folder_name=$to WHERE account_id=$aid AND folder_name=$id;
            UPDATE OR REPLACE MessageDetail  SET folder_name=$to WHERE account_id=$aid AND folder_name=$id;
            UPDATE CalendarEvent SET source_folder=$to WHERE account_id=$aid AND source_folder=$id;
            DELETE FROM Pop3LocalFolder WHERE account_id=$aid AND id=$id;
            """;
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$to",  refileTo);
        var id = cmd.Parameters.AddWithValue("$id", string.Empty);
        foreach (var f in list)
        {
            id.Value = f;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        KickSearchIndexer();
    }

    public async Task AddPop3CollectedUidlsAsync(Guid accountId, IEnumerable<string> uidls)
    {
        var list = uidls as IReadOnlyList<string> ?? uidls.ToList();
        if (list.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            "INSERT OR IGNORE INTO Pop3CollectedUidl (account_id, uidl) VALUES ($aid, $uidl);";
        var aid  = cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        var uidl = cmd.Parameters.AddWithValue("$uidl", string.Empty);
        foreach (var u in list)
        {
            uidl.Value = u;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task RemovePop3CollectedUidlsAsync(Guid accountId, IEnumerable<string> uidls)
    {
        var list = uidls as IReadOnlyList<string> ?? uidls.ToList();
        if (list.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM Pop3CollectedUidl WHERE account_id=$aid AND uidl=$uidl;";
        var aid  = cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        var uidl = cmd.Parameters.AddWithValue("$uidl", string.Empty);
        foreach (var u in list)
        {
            uidl.Value = u;
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
    }

    public async Task<Dictionary<string, bool>> LoadFolderReadStatesAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, is_read FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        var result = new Dictionary<string, bool>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result[r.GetString(0)] = r.GetInt64(1) != 0;
        return result;
    }

    public async Task<IReadOnlyList<(string Id, DateTimeOffset Date, bool IsRead)>> LoadFolderMessageStatesAsync(
        Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, date_ticks, is_read FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        var result = new List<(string, DateTimeOffset, bool)>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            result.Add((r.GetString(0), new DateTimeOffset(r.GetInt64(1), TimeSpan.Zero), r.GetInt64(2) != 0));
        return result;
    }

    public async Task<List<MailMessageSummary>> LoadRulesPendingSummariesAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT unique_id, account_id, folder_name, from_disp, to_addr, subject, date_ticks, is_read, preview_text, is_replied, is_forwarded, has_attachments, is_mailing_list, flag_id, internet_message_id, from_email, cc_addr " +
            "FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn AND rules_applied=0 ORDER BY date_ticks ASC;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        return await ReadSummariesAsync(cmd);
    }

    public async Task MarkRulesAppliedAsync(Guid accountId, string folderName, IEnumerable<string> messageIds)
    {
        var ids = messageIds as IReadOnlyList<string> ?? messageIds.ToList();
        if (ids.Count == 0) return;

        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        var sqlTx = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
        await using var mark = conn.CreateCommand();
        mark.Transaction = sqlTx;
        mark.CommandText =
            "UPDATE MessageSummary SET rules_applied=1 WHERE account_id=$aid AND folder_name=$fn AND unique_id=$uid AND rules_applied=0;";
        mark.Parameters.AddWithValue("$aid", accountId.ToString());
        mark.Parameters.AddWithValue("$fn",  folderName);
        var markUid = mark.Parameters.Add("$uid", SqliteType.Text);

        // The line only needs the newest of what is recorded here, so read just those rows back (a key lookup each)
        // rather than working it out again over the whole table.
        await using var read = conn.CreateCommand();
        read.Transaction = sqlTx;
        read.CommandText =
            "SELECT CAST(unique_id AS INTEGER), date_ticks FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn AND unique_id=$uid;";
        read.Parameters.AddWithValue("$aid", accountId.ToString());
        read.Parameters.AddWithValue("$fn",  folderName);
        var readUid = read.Parameters.Add("$uid", SqliteType.Text);

        long? maxNumeric = null, maxTicks = null;
        foreach (var id in ids)
        {
            markUid.Value = id;
            if (await mark.ExecuteNonQueryAsync() == 0) continue;
            readUid.Value = id;
            await using var r = await read.ExecuteReaderAsync();
            if (!await r.ReadAsync()) continue;
            maxNumeric = Math.Max(maxNumeric ?? 0, r.GetInt64(0));
            maxTicks = Math.Max(maxTicks ?? 0, r.GetInt64(1));
        }
        if (maxTicks is long ticks)
            await RaiseRulesWatermarkAsync(conn, sqlTx, accountId, folderName, maxNumeric ?? 0, ticks);
        await tx.CommitAsync();
    }

    public async Task MarkFolderRulesAppliedAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        // This runs on every sweep of every folder and almost always finds nothing waiting, so ask the waiting-rows index
        // before taking the write lock. What it does find sets the line, in the same transaction as recording it done.
        await using (var probe = conn.CreateCommand())
        {
            probe.CommandText =
                "SELECT EXISTS(SELECT 1 FROM MessageSummary WHERE account_id=$aid AND folder_name=$fn AND rules_applied=0);";
            probe.Parameters.AddWithValue("$aid", accountId.ToString());
            probe.Parameters.AddWithValue("$fn",  folderName);
            if (Convert.ToInt64(await probe.ExecuteScalarAsync(), CultureInfo.InvariantCulture) == 0) return;
        }

        await using var tx = await conn.BeginTransactionAsync();
        var sqlTx = (Microsoft.Data.Sqlite.SqliteTransaction)tx;
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = sqlTx;
        cmd.CommandText =
            "SELECT COUNT(*), MAX(CAST(unique_id AS INTEGER)), MAX(date_ticks) FROM MessageSummary " +
            "WHERE account_id=$aid AND folder_name=$fn AND rules_applied=0;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        long waiting, maxNumeric = 0, maxTicks = 0;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            await r.ReadAsync();
            waiting = r.GetInt64(0);
            if (waiting > 0)
            {
                maxNumeric = r.GetInt64(1);
                maxTicks = r.GetInt64(2);
            }
        }
        if (waiting == 0) return;

        cmd.CommandText =
            "UPDATE MessageSummary SET rules_applied=1 WHERE account_id=$aid AND folder_name=$fn AND rules_applied=0;";
        await cmd.ExecuteNonQueryAsync();
        await RaiseRulesWatermarkAsync(conn, sqlTx, accountId, folderName, maxNumeric, maxTicks);
        await tx.CommitAsync();
    }

    /// <summary>
    /// Raises the folder's arrival line to at least the given id and date — never lowers it, so mail a rule has since moved
    /// out still counts (#712).
    /// </summary>
    private static async Task RaiseRulesWatermarkAsync(
        SqliteConnection conn, Microsoft.Data.Sqlite.SqliteTransaction tx, Guid accountId, string folderName,
        long maxNumericId, long maxDateTicks)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO RulesWatermark(account_id, folder_name, max_numeric_id, max_date_ticks)
            VALUES($aid, $fn, $num, $ticks)
            ON CONFLICT(account_id, folder_name) DO UPDATE SET
                max_numeric_id = MAX(max_numeric_id, excluded.max_numeric_id),
                max_date_ticks = MAX(max_date_ticks, excluded.max_date_ticks);
            """;
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        cmd.Parameters.AddWithValue("$num", maxNumericId);
        cmd.Parameters.AddWithValue("$ticks", maxDateTicks);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<bool> AccountHasRulesSettledMailAsync(Guid accountId, string exceptIdsStartingWith)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT EXISTS(SELECT 1 FROM MessageSummary WHERE account_id=$aid AND rules_applied=1 " +
            "AND substr(unique_id, 1, length($prefix)) <> $prefix);";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$prefix", exceptIdsStartingWith);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) != 0;
    }

    public async Task EnsureRulesWatermarkAsync(Guid accountId, string folderName, long maxNumericId, long maxDateTicks)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "INSERT OR IGNORE INTO RulesWatermark(account_id, folder_name, max_numeric_id, max_date_ticks) VALUES($aid, $fn, $num, $ticks);";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        cmd.Parameters.AddWithValue("$num", maxNumericId);
        cmd.Parameters.AddWithValue("$ticks", maxDateTicks);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<(long? MaxNumericId, long? MaxDateTicks)> GetRulesSettledBoundaryAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT max_numeric_id, max_date_ticks FROM RulesWatermark WHERE account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        await using var r = await cmd.ExecuteReaderAsync();
        if (!await r.ReadAsync()) return (null, null);
        return (r.GetInt64(0), r.GetInt64(1));
    }

    public async Task<string> GetMaxMessageKeyAsync(Guid accountId, string folderName)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        // IMAP stores plain decimal UID strings; compute the numeric high-water mark via CAST so
        // "9" < "10" sorts correctly (lexicographic MAX would not). Graph rows are non-numeric and
        // CAST to 0 — harmless, since Graph never reads this value.
        cmd.CommandText =
            "SELECT COALESCE(MAX(CAST(unique_id AS INTEGER)), 0) FROM MessageSummary " +
            "WHERE account_id=$aid AND folder_name=$fn;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fn",  folderName);
        var result = await cmd.ExecuteScalarAsync();
        var max = result is long l ? l : 0L;
        return max.ToString(CultureInfo.InvariantCulture);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────

    private static async Task<List<MailMessageSummary>> ReadSummariesAsync(SqliteCommand cmd)
    {
        var list = new List<MailMessageSummary>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new MailMessageSummary
            {
                MessageId   = r.GetString(0),
                AccountId   = Guid.Parse(r.GetString(1)),
                FolderName  = r.GetString(2),
                From        = r.GetString(3),
                To          = r.GetString(4),
                Subject     = r.GetString(5),
                Date        = new DateTimeOffset(r.GetInt64(6), TimeSpan.Zero),
                IsRead      = r.GetInt64(7) != 0,
                // Repaired on read. The #1341 pass in LegacyCharsetCacheRepair clears C1 previews once,
                // but IMAP previews stored after it, until the summary path repaired them too, still
                // hold C1 characters where the curly quotes, dashes and euro sign belong.
                Preview     = MimeText.RepairC1(r.GetString(8)),
                IsReplied      = r.GetInt64(9) != 0,
                IsForwarded    = r.GetInt64(10) != 0,
                HasAttachments = r.GetInt64(11) != 0,
                IsMailingList  = r.GetInt64(12) != 0,
                FlagId         = r.IsDBNull(13) ? null : r.GetString(13),
                InternetMessageId = r.IsDBNull(14) ? string.Empty : r.GetString(14),
                FromEmail         = r.IsDBNull(15) ? string.Empty : r.GetString(15),
                Cc                = r.IsDBNull(16) ? string.Empty : r.GetString(16),
            });
        }
        return list;
    }

    public async Task<int> CountSummariesAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM MessageSummary WHERE account_id = @id";
        cmd.Parameters.AddWithValue("@id", accountId.ToString());
        var result = await cmd.ExecuteScalarAsync();
        return result != null && result != DBNull.Value ? Convert.ToInt32(result) : 0;
    }

    public async Task<Dictionary<string, int>> CountSummariesByFolderAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT folder_name, COUNT(*) FROM MessageSummary WHERE account_id = @id GROUP BY folder_name";
        cmd.Parameters.AddWithValue("@id", accountId.ToString());
        var byFolder = new Dictionary<string, int>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            byFolder[reader.GetString(0)] = reader.GetInt32(1);
        return byFolder;
    }

    public async Task<Dictionary<string, (int Total, int Unread)>> CountMessagesByFolderAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT folder_name, COUNT(*), SUM(CASE WHEN is_read = 0 THEN 1 ELSE 0 END) " +
            "FROM MessageSummary WHERE account_id = @id GROUP BY folder_name";
        cmd.Parameters.AddWithValue("@id", accountId.ToString());
        var byFolder = new Dictionary<string, (int, int)>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            byFolder[reader.GetString(0)] = (reader.GetInt32(1), reader.GetInt32(2));
        return byFolder;
    }

    public async Task<int> RefileMessagesAsync(
        Guid accountId, string fromFolder, string toFolder, IEnumerable<string> messageIds, bool copy)
    {
        var ids = messageIds as IReadOnlyList<string> ?? messageIds.ToList();
        if (ids.Count == 0 || string.Equals(fromFolder, toFolder, StringComparison.Ordinal)) return 0;

        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        int refiled = 0;
        // Chunked for the same reason DeleteSummariesAsync is: SQLite compiles a bounded number of
        // parameters (~999), and the caller may be emptying a whole folder into Trash.
        const int chunkSize = 500;
        for (int offset = 0; offset < ids.Count; offset += chunkSize)
        {
            var count = Math.Min(chunkSize, ids.Count - offset);
            var placeholders = string.Join(',', Enumerable.Range(0, count).Select(i => $"$u{i}"));

            await using var cmd = conn.CreateCommand();
            cmd.CommandText = copy
                // Column lists read from the live schema rather than written out here: the point of
                // moving rows in SQL is that nothing is lost in transit, and a hand-written list
                // would quietly stop carrying the next column someone adds.
                ? await CopyRowsSqlAsync(conn, placeholders)
                // UPDATE OR REPLACE, not UPDATE: an id already filed in the destination (the same
                // message copied there earlier) would otherwise collide with the primary key and
                // abort the whole transaction.
                //
                // The CalendarEvent leg retargets a harvested invite's back-link to the message's
                // new home. Without it the event still points at the folder the message left, and
                // "open the invitation" from the calendar dead-ends — the failure
                // ClearOrphanedCalendarSourceLinksAsync exists to prevent, arriving by a route it
                // cannot see (the detail row exists, just not where the event says).
                : $"""
                   UPDATE OR REPLACE MessageSummary SET folder_name=$to
                     WHERE account_id=$aid AND folder_name=$from AND unique_id IN ({placeholders});
                   UPDATE OR REPLACE MessageDetail  SET folder_name=$to
                     WHERE account_id=$aid AND folder_name=$from AND unique_id IN ({placeholders});
                   UPDATE CalendarEvent SET source_folder=$to
                     WHERE account_id=$aid AND source_folder=$from AND source_message_id IN ({placeholders});
                   """;
            cmd.Parameters.AddWithValue("$aid",  accountId.ToString());
            cmd.Parameters.AddWithValue("$from", fromFolder);
            cmd.Parameters.AddWithValue("$to",   toFolder);
            for (int i = 0; i < count; i++)
                cmd.Parameters.AddWithValue($"$u{i}", ids[offset + i]);

            // Two statements touch MessageSummary and MessageDetail; the summary is the row that
            // exists for every message, so its count is how many were actually there to re-file.
            await using (var counting = conn.CreateCommand())
            {
                counting.CommandText =
                    $"SELECT COUNT(*) FROM MessageSummary WHERE account_id=$aid AND folder_name=$from AND unique_id IN ({placeholders});";
                counting.Parameters.AddWithValue("$aid",  accountId.ToString());
                counting.Parameters.AddWithValue("$from", fromFolder);
                for (int i = 0; i < count; i++)
                    counting.Parameters.AddWithValue($"$u{i}", ids[offset + i]);
                refiled += Convert.ToInt32(await counting.ExecuteScalarAsync() ?? 0);
            }

            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        KickSearchIndexer();
        return refiled;
    }

    public async Task<int> RenameFolderAsync(Guid accountId, string oldFullName, string newFullName, char separator)
    {
        if (string.IsNullOrEmpty(oldFullName) || string.Equals(oldFullName, newFullName, StringComparison.Ordinal))
            return 0;

        // The folder itself, and every folder inside it: the old path followed by the separator. The
        // prefix is compared with substr rather than LIKE, so a '%' or '_' in a folder name is only
        // itself; the rest of a subfolder's path is carried across as it was.
        const string inScope = "(folder_name = $old OR substr(folder_name, 1, length($prefix)) = $prefix)";
        const string renamed = "$new || substr(folder_name, length($old) + 1)";

        await using var conn = await OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        // Counted first: the summary is the row every cached message has.
        cmd.CommandText = $"SELECT COUNT(*) FROM MessageSummary WHERE account_id = $aid AND {inScope};";
        cmd.Parameters.AddWithValue("$aid",    accountId.ToString());
        cmd.Parameters.AddWithValue("$old",    oldFullName);
        cmd.Parameters.AddWithValue("$new",    newFullName);
        cmd.Parameters.AddWithValue("$prefix", oldFullName + separator);
        var moved = Convert.ToInt32(await cmd.ExecuteScalarAsync() ?? 0);

        // UPDATE OR REPLACE for the keyed tables, as RefileMessagesAsync does: a row already filed
        // under the new name (a folder of that name that existed once and left rows behind) would
        // otherwise collide on the primary key and abort the whole rename. The search index follows
        // MessageSummary through its update trigger.
        cmd.CommandText = $"""
            UPDATE OR REPLACE MessageSummary SET folder_name = {renamed} WHERE account_id = $aid AND {inScope};
            UPDATE OR REPLACE MessageDetail  SET folder_name = {renamed} WHERE account_id = $aid AND {inScope};
            UPDATE OR REPLACE RulesWatermark SET folder_name = {renamed} WHERE account_id = $aid AND {inScope};
            UPDATE CalendarEvent SET source_folder = $new || substr(source_folder, length($old) + 1)
              WHERE account_id = $aid
                AND (source_folder = $old OR substr(source_folder, 1, length($prefix)) = $prefix);
            UPDATE Outbox SET draft_folder_name = $new || substr(draft_folder_name, length($old) + 1)
              WHERE account_id = $aid
                AND (draft_folder_name = $old OR substr(draft_folder_name, 1, length($prefix)) = $prefix);
            """;
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        KickSearchIndexer();
        return moved;
    }

    /// <summary>
    /// <c>INSERT OR REPLACE … SELECT</c> for both message tables, with <c>folder_name</c> swapped for
    /// the destination and every other column carried across verbatim. The column names come from
    /// <c>PRAGMA table_info</c> so the copy stays complete as the schema grows — the same guarantee
    /// the row-by-row version had by re-filing loaded objects, without loading them.
    /// </summary>
    private static async Task<string> CopyRowsSqlAsync(SqliteConnection conn, string placeholders)
    {
        var sql = new StringBuilder();
        foreach (var table in new[] { "MessageSummary", "MessageDetail" })
        {
            var columns = await ColumnNamesAsync(conn, table);
            var projected = string.Join(", ", columns.Select(c => c == "folder_name" ? "$to" : c));
            sql.Append($"INSERT OR REPLACE INTO {table} ({string.Join(", ", columns)}) ")
               .Append($"SELECT {projected} FROM {table} ")
               .Append($"WHERE account_id=$aid AND folder_name=$from AND unique_id IN ({placeholders});");
        }
        return sql.ToString();
    }

    private static async Task<List<string>> ColumnNamesAsync(SqliteConnection conn, string table)
    {
        await using var cmd = conn.CreateCommand();
        // Table names here are compile-time literals, never user input.
        cmd.CommandText = $"PRAGMA table_info({table});";
        var names = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            names.Add(r.GetString(1));
        return names;
    }

    public async Task<DateTimeOffset?> GetOldestMessageDateAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT MIN(date_ticks) FROM MessageSummary WHERE account_id = @id";
        cmd.Parameters.AddWithValue("@id", accountId.ToString());
        var result = await cmd.ExecuteScalarAsync();
        if (result == null || result == DBNull.Value) return null;
        var ticks = Convert.ToInt64(result);
        return ticks > 0 ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync();
        return c;
    }

    /// <summary>Lightweight DTO for serializing attachment metadata to JSON (no Content bytes).</summary>
    private sealed record AttachmentMeta(
        string  FileName,
        string  ContentType,
        long    FileSize,
        string? PartSpecifier);

    // ── Calendar events ──────────────────────────────────────────────────────────

    public async Task UpsertCalendarEventAsync(CalendarEvent evt)
    {
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO CalendarEvent(uid, account_id, summary, description, location,
                                      organizer, organizer_name, start_time_ticks, end_time_ticks,
                                      sequence, method, source_message_id, source_folder, response_status,
                                      is_all_day, recurrence_rule, exdates, is_graph, calendar_id, calendar_name,
                                      resource_url, event_type, attendees_json, user_organizes)
            VALUES($uid, $aid, $sum, $desc, $loc, $org, $orgn, $st, $et, $seq, $meth, $smid, $sf, $rs, $allday, $rrule, $exd, $graph, $calid, $calname, $resurl, $etype, $attn, $uorg)
            ON CONFLICT(uid, account_id) DO UPDATE SET
                summary           = excluded.summary,
                description       = excluded.description,
                location          = excluded.location,
                organizer         = excluded.organizer,
                organizer_name    = excluded.organizer_name,
                start_time_ticks  = excluded.start_time_ticks,
                end_time_ticks    = excluded.end_time_ticks,
                sequence          = excluded.sequence,
                method            = excluded.method,
                source_message_id = excluded.source_message_id,
                source_folder     = excluded.source_folder,
                is_all_day        = excluded.is_all_day,
                recurrence_rule   = excluded.recurrence_rule,
                exdates           = excluded.exdates,
                -- Preserve an existing calendar tag when the incoming row is untagged (e.g. a server
                -- write-back that targets the default calendar and carries no tag); the next full
                -- sync re-tags it. A non-empty incoming tag always wins.
                calendar_id       = CASE WHEN excluded.calendar_id   = '' THEN calendar_id   ELSE excluded.calendar_id   END,
                calendar_name     = CASE WHEN excluded.calendar_name = '' THEN calendar_name ELSE excluded.calendar_name END,
                -- Preserve a stored CalDAV resource href when the incoming row carries none (a local
                -- create/edit write-back has no href until the next read-sync captures the real one).
                resource_url      = CASE WHEN excluded.resource_url  = '' THEN resource_url  ELSE excluded.resource_url  END,
                -- The server's copy always carries the event's current kind (empty = ordinary).
                event_type        = excluded.event_type,
                attendees_json    = excluded.attendees_json,
                user_organizes    = excluded.user_organizes
            WHERE CalendarEvent.is_graph = 0 OR excluded.is_graph = 1;
            """;
        // The DO UPDATE ... WHERE guard: server-synced rows (is_graph=1) are owned by the calendar
        // sync service; the invite harvest and local authoring paths (which write is_graph=0) must
        // never overwrite them on a UID collision. The sync service's own write-back stores the
        // server's returned copy WITH is_graph=1 (excluded.is_graph=1), which must update the row —
        // without that clause a successful server edit left the local copy stale until the next
        // replace-slice sync.
        cmd.Parameters.AddWithValue("$uid",  evt.Uid);
        cmd.Parameters.AddWithValue("$aid",  evt.AccountId.ToString());
        cmd.Parameters.AddWithValue("$sum",  evt.Summary);
        cmd.Parameters.AddWithValue("$desc", evt.Description);
        cmd.Parameters.AddWithValue("$loc",  evt.Location);
        cmd.Parameters.AddWithValue("$org",  evt.Organizer);
        cmd.Parameters.AddWithValue("$orgn", evt.OrganizerName);
        cmd.Parameters.AddWithValue("$st",   (object?)evt.StartTimeTicks ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$et",   (object?)evt.EndTimeTicks ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seq",  (object?)evt.Sequence ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$meth", (object?)evt.Method ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$smid", evt.SourceMessageId);
        cmd.Parameters.AddWithValue("$sf",   evt.SourceFolder);
        cmd.Parameters.AddWithValue("$rs",   (int)evt.ResponseStatus);
        cmd.Parameters.AddWithValue("$allday", evt.IsAllDay ? 1 : 0);
        cmd.Parameters.AddWithValue("$rrule", (object?)evt.RecurrenceRule ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$exd",  (object?)evt.ExDates ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$graph", evt.IsGraph ? 1 : 0);
        cmd.Parameters.AddWithValue("$calid", evt.CalendarId);
        cmd.Parameters.AddWithValue("$calname", evt.CalendarName);
        cmd.Parameters.AddWithValue("$resurl", evt.ResourceUrl);
        cmd.Parameters.AddWithValue("$etype", evt.ProviderEventType);
        cmd.Parameters.AddWithValue("$attn", EventAttendees.ToJson(evt.Attendees));
        cmd.Parameters.AddWithValue("$uorg", evt.UserIsOrganizer is { } uorg ? (uorg ? 1 : 0) : DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
    }

    public async Task ReplaceGraphCalendarEventsAsync(Guid accountId, IReadOnlyList<CalendarEvent> events)
    {
        // Replace-slice semantics (v1, no delta tokens): each sync deletes the account's previous
        // Graph-sourced rows and inserts the fresh window, all in one transaction, so events that
        // vanished on the server disappear locally. Harvested-invite and local rows (is_graph=0)
        // are untouched.
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var del = conn.CreateCommand())
        {
            del.CommandText = "DELETE FROM CalendarEvent WHERE account_id = $aid AND is_graph = 1;";
            del.Parameters.AddWithValue("$aid", accountId.ToString());
            await del.ExecuteNonQueryAsync();
        }

        await using (var ins = conn.CreateCommand())
        {
            // INSERT OR REPLACE: defensive against a duplicate occurrence id within one payload,
            // and against a (astronomically unlikely) collision with a harvested invite's UID —
            // the Graph copy wins for the (uid, account) key.
            ins.CommandText = """
                INSERT OR REPLACE INTO CalendarEvent(uid, account_id, summary, description, location,
                                          organizer, organizer_name, start_time_ticks, end_time_ticks,
                                          sequence, method, source_message_id, source_folder, response_status,
                                          is_all_day, recurrence_rule, exdates, is_graph, calendar_id, calendar_name,
                                          resource_url, event_type, attendees_json, user_organizes)
                VALUES($uid, $aid, $sum, $desc, $loc, $org, $orgn, $st, $et, $seq, $meth, $smid, $sf, $rs, $allday, $rrule, $exd, 1, $calid, $calname, $resurl, $etype, $attn, $uorg);
                """;
            var pUid  = ins.Parameters.Add("$uid",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pAid  = ins.Parameters.Add("$aid",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pSum  = ins.Parameters.Add("$sum",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pDesc = ins.Parameters.Add("$desc", Microsoft.Data.Sqlite.SqliteType.Text);
            var pLoc  = ins.Parameters.Add("$loc",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pOrg  = ins.Parameters.Add("$org",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pOrgn = ins.Parameters.Add("$orgn", Microsoft.Data.Sqlite.SqliteType.Text);
            var pSt   = ins.Parameters.Add("$st",   Microsoft.Data.Sqlite.SqliteType.Integer);
            var pEt   = ins.Parameters.Add("$et",   Microsoft.Data.Sqlite.SqliteType.Integer);
            var pSeq  = ins.Parameters.Add("$seq",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pMeth = ins.Parameters.Add("$meth", Microsoft.Data.Sqlite.SqliteType.Text);
            var pSmid = ins.Parameters.Add("$smid", Microsoft.Data.Sqlite.SqliteType.Text);
            var pSf   = ins.Parameters.Add("$sf",   Microsoft.Data.Sqlite.SqliteType.Text);
            var pRs   = ins.Parameters.Add("$rs",   Microsoft.Data.Sqlite.SqliteType.Integer);
            var pAll  = ins.Parameters.Add("$allday", Microsoft.Data.Sqlite.SqliteType.Integer);
            var pRr   = ins.Parameters.Add("$rrule", Microsoft.Data.Sqlite.SqliteType.Text);
            var pExd  = ins.Parameters.Add("$exd",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pCid  = ins.Parameters.Add("$calid",   Microsoft.Data.Sqlite.SqliteType.Text);
            var pCn   = ins.Parameters.Add("$calname", Microsoft.Data.Sqlite.SqliteType.Text);
            var pRes  = ins.Parameters.Add("$resurl",  Microsoft.Data.Sqlite.SqliteType.Text);
            var pEtp  = ins.Parameters.Add("$etype",   Microsoft.Data.Sqlite.SqliteType.Text);
            var pAttn = ins.Parameters.Add("$attn",    Microsoft.Data.Sqlite.SqliteType.Text);
            var pUorg = ins.Parameters.Add("$uorg",    Microsoft.Data.Sqlite.SqliteType.Integer);

            foreach (var evt in events)
            {
                pUid.Value  = evt.Uid;
                pAid.Value  = accountId.ToString();
                pSum.Value  = evt.Summary;
                pDesc.Value = evt.Description;
                pLoc.Value  = evt.Location;
                pOrg.Value  = evt.Organizer;
                pOrgn.Value = evt.OrganizerName;
                pSt.Value   = (object?)evt.StartTimeTicks ?? DBNull.Value;
                pEt.Value   = (object?)evt.EndTimeTicks ?? DBNull.Value;
                pSeq.Value  = (object?)evt.Sequence ?? DBNull.Value;
                pMeth.Value = (object?)evt.Method ?? DBNull.Value;
                pSmid.Value = evt.SourceMessageId;
                pSf.Value   = evt.SourceFolder;
                pRs.Value   = (int)evt.ResponseStatus;
                pAll.Value  = evt.IsAllDay ? 1 : 0;
                pRr.Value   = (object?)evt.RecurrenceRule ?? DBNull.Value;
                pExd.Value  = (object?)evt.ExDates ?? DBNull.Value;
                pCid.Value  = evt.CalendarId;
                pCn.Value   = evt.CalendarName;
                pRes.Value  = evt.ResourceUrl;
                pEtp.Value  = evt.ProviderEventType;
                pAttn.Value = EventAttendees.ToJson(evt.Attendees);
                pUorg.Value = evt.UserIsOrganizer is { } uorg ? (uorg ? 1 : 0) : DBNull.Value;
                await ins.ExecuteNonQueryAsync();
            }
        }

        await tx.CommitAsync();
    }

    public async Task<List<CalendarEvent>> LoadCalendarEventsAsync()
    {
        var list = new List<CalendarEvent>();
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT uid, account_id, summary, description, location, organizer, organizer_name,
                   start_time_ticks, end_time_ticks, sequence, method, source_message_id,
                   source_folder, response_status, is_all_day, recurrence_rule, exdates, is_graph,
                   calendar_id, calendar_name, resource_url, event_type, attendees_json, user_organizes
            FROM CalendarEvent
            ORDER BY start_time_ticks IS NULL, start_time_ticks ASC;
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new CalendarEvent
            {
                Uid              = r.GetString(0),
                AccountId        = Guid.Parse(r.GetString(1)),
                Summary          = r.GetString(2),
                Description      = r.GetString(3),
                Location         = r.GetString(4),
                Organizer        = r.GetString(5),
                OrganizerName    = r.GetString(6),
                StartTimeTicks   = r.IsDBNull(7) ? null : r.GetInt64(7),
                EndTimeTicks     = r.IsDBNull(8) ? null : r.GetInt64(8),
                Sequence         = r.IsDBNull(9) ? null : r.GetString(9),
                Method           = r.IsDBNull(10) ? null : r.GetString(10),
                SourceMessageId  = r.GetString(11),
                SourceFolder     = r.GetString(12),
                ResponseStatus   = (CalendarResponseStatus)r.GetInt32(13),
                IsAllDay         = !r.IsDBNull(14) && r.GetInt32(14) != 0,
                RecurrenceRule   = r.IsDBNull(15) ? null : r.GetString(15),
                ExDates          = r.IsDBNull(16) ? null : r.GetString(16),
                IsGraph          = !r.IsDBNull(17) && r.GetInt32(17) != 0,
                CalendarId       = r.IsDBNull(18) ? string.Empty : r.GetString(18),
                CalendarName     = r.IsDBNull(19) ? string.Empty : r.GetString(19),
                ResourceUrl      = r.IsDBNull(20) ? string.Empty : r.GetString(20),
                ProviderEventType = r.IsDBNull(21) ? string.Empty : r.GetString(21),
                Attendees        = EventAttendees.FromJson(r.IsDBNull(22) ? null : r.GetString(22)),
                UserIsOrganizer  = r.IsDBNull(23) ? null : r.GetInt32(23) != 0,
            });
        }
        return list;
    }

    public async Task<IReadOnlyList<CalendarSourceInfo>> LoadCalendarSourcesAsync()
    {
        var list = new List<CalendarSourceInfo>();
        var recorded = new HashSet<Guid>();
        await using var conn = await OpenAsync();

        // What the providers actually reported, written by the sync when it enumerates calendars.
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT account_id, calendar_id, calendar_name, can_write
                FROM CalendarSource
                ORDER BY calendar_name COLLATE NOCASE;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var accountId = Guid.Parse(r.GetString(0));
                recorded.Add(accountId);
                // The empty-id row records the enumeration itself, not a calendar — see
                // ReplaceCalendarSourcesAsync.
                var calendarId = r.GetString(1);
                if (calendarId.Length == 0) continue;
                list.Add(new CalendarSourceInfo(accountId, calendarId, r.GetString(2), r.GetInt32(3) != 0));
            }
        }

        // Accounts the sync has not enumerated yet — a profile upgraded between releases, or one
        // whose first sync of the session has not landed. Fall back to the calendars its synced rows
        // are tagged with, which is the whole list this used to return, so the folder tree does not
        // empty out while waiting. Assumed writable: that is what they were treated as before.
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                SELECT DISTINCT account_id, calendar_id, calendar_name
                FROM CalendarEvent
                WHERE is_graph = 1 AND calendar_id <> ''
                ORDER BY calendar_name COLLATE NOCASE;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
            {
                var accountId = Guid.Parse(r.GetString(0));
                if (recorded.Contains(accountId)) continue;
                list.Add(new CalendarSourceInfo(accountId, r.GetString(1), r.GetString(2), CanWrite: true));
            }
        }

        // Ordered here rather than left to SQL. SQLite's NOCASE folds ASCII A-Z and nothing else, so
        // it fixes "apple after Zulu" but strands every accented name — Ärger and Ábel sort after
        // every unaccented calendar, and not even against each other. Both the picker and the folder
        // tree show this order and are read down by ear, so it has to be the order a person would
        // put them in. Sorting the combined list also stops the recorded accounts from bunching
        // ahead of the un-enumerated ones.
#pragma warning disable CA1309 // Ordinal is what this must NOT be: see the paragraph above — the
        // order is read aloud, so it has to be the one the user's own language puts names in, not
        // the one their code points fall in. This is display order, never a lookup key.
        list.Sort((a, b) => string.Compare(a.CalendarName, b.CalendarName, StringComparison.CurrentCultureIgnoreCase));
#pragma warning restore CA1309
        return list;
    }

    /// <summary>
    /// Replaces one account's recorded calendar list. Called by the sync each time it enumerates,
    /// so a calendar the user has deleted or unsubscribed from stops being offered.
    /// </summary>
    public async Task ReplaceCalendarSourcesAsync(Guid accountId, IReadOnlyList<CalendarSourceInfo> sources)
    {
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var del = conn.CreateCommand())
        {
            del.CommandText = "DELETE FROM CalendarSource WHERE account_id=$aid;";
            del.Parameters.AddWithValue("$aid", accountId.ToString());
            await del.ExecuteNonQueryAsync();
        }

        // A row with an empty calendar_id records the FACT of the enumeration, separately from
        // what it found. Without it an account whose calendar list legitimately came back empty
        // would look un-enumerated forever, and LoadCalendarSourcesAsync would fall back to the
        // calendars its stale rows are tagged with — resurrecting exactly the unsubscribed
        // calendar the per-account fallback exists to keep out, and marking it writable too.
        await using (var marker = conn.CreateCommand())
        {
            marker.CommandText = """
                INSERT OR REPLACE INTO CalendarSource (account_id, calendar_id, calendar_name, can_write)
                VALUES ($aid, '', '', 0);
                """;
            marker.Parameters.AddWithValue("$aid", accountId.ToString());
            await marker.ExecuteNonQueryAsync();
        }

        foreach (var src in sources)
        {
            if (string.IsNullOrEmpty(src.CalendarId)) continue;
            await using var ins = conn.CreateCommand();
            ins.CommandText = """
                INSERT OR REPLACE INTO CalendarSource (account_id, calendar_id, calendar_name, can_write)
                VALUES ($aid, $cid, $name, $write);
                """;
            ins.Parameters.AddWithValue("$aid", accountId.ToString());
            ins.Parameters.AddWithValue("$cid", src.CalendarId);
            ins.Parameters.AddWithValue("$name", src.CalendarName ?? string.Empty);
            ins.Parameters.AddWithValue("$write", src.CanWrite ? 1 : 0);
            await ins.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }

    /// <summary>Forgets an account's calendar list (its calendar sync was switched off, or it was removed).</summary>
    public async Task DeleteCalendarSourcesAsync(Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM CalendarSource WHERE account_id=$aid;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task UpdateCalendarResponseStatusAsync(string uid, Guid accountId, CalendarResponseStatus status)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "UPDATE CalendarEvent SET response_status=$rs WHERE uid=$uid AND account_id=$aid;";
        cmd.Parameters.AddWithValue("$rs",  (int)status);
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task DeleteCalendarEventAsync(string uid, Guid accountId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "DELETE FROM CalendarEvent WHERE uid=$uid AND account_id=$aid;";
        cmd.Parameters.AddWithValue("$uid", uid);
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<(Guid AccountId, string FolderName, string MessageId, string IcsText)>> LoadAllCalendarIcsAsync()
    {
        var list = new List<(Guid, string, string, string)>();
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT account_id, folder_name, unique_id, calendar_ics
            FROM MessageDetail
            WHERE calendar_ics IS NOT NULL AND calendar_ics != '';
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add((
                Guid.Parse(r.GetString(0)),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3)));
        }
        return list;
    }

    public async Task ClearOrphanedCalendarSourceLinksAsync()
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        // Clear source_message_id and source_folder on any CalendarEvent whose
        // source MessageDetail row no longer exists.  This happens when the local
        // message cache purges old messages (sync window rolls forward or the user
        // deletes a message) but the CalendarEvent outlives it.  After clearing,
        // OpenSourceMessage silently no-ops for these events instead of failing with
        // "Message UID N not found".
        // is_graph = 0 guard: Graph-synced rows never reference an invite email (their source
        // fields are already empty) and are owned by the sync's replace-slice — the invite
        // harvest's cleanup must not touch them.
        cmd.CommandText = """
            UPDATE CalendarEvent
            SET source_message_id = '', source_folder = ''
            WHERE source_message_id != ''
              AND is_graph = 0
              AND NOT EXISTS (
                  SELECT 1 FROM MessageDetail md
                  WHERE md.unique_id   = CalendarEvent.source_message_id
                    AND md.account_id  = CalendarEvent.account_id
                    AND md.folder_name = CalendarEvent.source_folder
              );
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    // ── Graph delta cursors (PR 7b) ──────────────────────────────────────────────

    public async Task<string?> GetDeltaTokenAsync(Guid accountId, string folderId)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT delta_token FROM DeltaToken WHERE account_id=$aid AND folder_id=$fid;";
        cmd.Parameters.AddWithValue("$aid", accountId.ToString());
        cmd.Parameters.AddWithValue("$fid", folderId);
        var result = await cmd.ExecuteScalarAsync();
        return result as string;
    }

    public async Task SetDeltaTokenAsync(Guid accountId, string folderId, string deltaToken)
    {
        await using var conn = await OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO DeltaToken(account_id, folder_id, delta_token, updated_utc)
            VALUES($aid, $fid, $token, $now)
            ON CONFLICT(account_id, folder_id) DO UPDATE SET
                delta_token = excluded.delta_token,
                updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$aid",   accountId.ToString());
        cmd.Parameters.AddWithValue("$fid",   folderId);
        cmd.Parameters.AddWithValue("$token", deltaToken);
        cmd.Parameters.AddWithValue("$now",   DateTime.UtcNow.Ticks);
        await cmd.ExecuteNonQueryAsync();
    }
}
