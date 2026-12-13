// Recent folders on the Move to Folder and Copy to Folder submenus.
//
// Every successful move or copy puts its destination at the front of that account's list of recent
// folders. The submenus offer the newest few that the messages at hand can be filed into, each
// labelled with its account as well as its folder, so two accounts' Inboxes can be told apart.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Services;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

public class RecentFoldersTests
{
    private static readonly Guid WorkId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid HomeId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private sealed class AccountsStub(params AccountModel[] accounts) : IAccountService
    {
        public List<AccountModel> LoadAccounts() => [.. accounts];
        public void SaveAccounts(List<AccountModel> a) { }
        public void SetDefaultAccount(Guid accountId) { }
    }

    /// <summary>
    /// Moves and copies that can be made to fail, and accounts that can or cannot take messages from
    /// another account (IMAP can; Microsoft 365 cannot, for now). Re-lists IMailService so its own
    /// CanAppendMessages replaces the interface's default.
    /// </summary>
    private sealed class Mail : StubImapMailServiceBase, IMailService
    {
        public bool Fail { get; set; }
        public HashSet<Guid> Appendable { get; } = [WorkId, HomeId];

        public bool CanAppendMessages(Guid accountId) => Appendable.Contains(accountId);

        public override Task MoveMessagesAsync(Guid accountId, string folderName, IList<string> messageIds,
                                               string destinationFolder, CancellationToken ct = default)
            => Fail ? Task.FromException(new InvalidOperationException("server said no")) : Task.CompletedTask;

        public override Task CopyMessagesAsync(Guid accountId, string folderName, IList<string> messageIds,
                                               string destinationFolder, CancellationToken ct = default)
            => Fail ? Task.FromException(new InvalidOperationException("server said no")) : Task.CompletedTask;
    }

    private static MailFolderModel Folder(Guid accountId, string fullName) => new()
    {
        AccountId   = accountId,
        FullName    = fullName,
        DisplayName = fullName.Split('/')[^1],
    };

    private static MailMessageSummary Message(Guid accountId, string folder = "INBOX", string id = "1") => new()
    {
        MessageId  = id,
        AccountId  = accountId,
        FolderName = folder,
    };

    private static async Task<(MainViewModel Vm, IConfigService Config, Mail Mail)> MakeVmAsync(IConfigService? config = null)
    {
        config ??= new StubConfigService();
        var mail  = new Mail();
        var store = new StubLocalStoreService();
        store.SeededFolders[WorkId] =
        [
            Folder(WorkId, "INBOX"), Folder(WorkId, "Archive"), Folder(WorkId, "Projects/2026"),
            Folder(WorkId, "Receipts"), Folder(WorkId, "Travel"),
        ];
        store.SeededFolders[HomeId] = [Folder(HomeId, "INBOX"), Folder(HomeId, "Archive")];

        var vm = new MainViewModel(
            mail,
            new AccountsStub(
                new AccountModel { Id = WorkId, AccountName = "Work" },
                new AccountModel { Id = HomeId, AccountName = "Home" }),
            new StubCredentialService(), store, new StubOAuthService(),
            new StubSyncService(), config, new StubCommandRegistry(), new StubViewService(),
            new StubRuleService(), new StubSmtpService());
        vm.LoadAccountList();
        await vm.InitialLoadAsync();
        return (vm, config, mail);
    }

    private static List<string> Labels(MainViewModel vm, params MailMessageSummary[] messages) =>
        vm.RecentDestinationsFor(messages).Select(c => c.Label).ToList();

    [Fact]
    public async Task NothingIsOfferedBeforeAnythingIsFiled()
    {
        var (vm, _, _) = await MakeVmAsync();

        Assert.Empty(vm.RecentDestinationsFor([Message(WorkId)]));
    }

    [Fact]
    public async Task MovesAndCopiesShareOneListNewestFirst()
    {
        var (vm, _, _) = await MakeVmAsync();

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        await vm.CopySelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Receipts"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "3")], Folder(WorkId, "Travel"));

        Assert.Equal<string>(["Travel in Work", "Receipts in Work", "Archive in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task FilingToAFolderAgainMovesItToTheFrontWithoutRepeatingIt()
    {
        var (vm, config, _) = await MakeVmAsync();

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Travel"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "3")], Folder(WorkId, "Archive"));

        Assert.Equal<string>(["Archive in Work", "Travel in Work"], Labels(vm, Message(WorkId)));
        Assert.Equal(2, config.Load().Accounts[WorkId].RecentFolders.Count);
    }

    [Fact]
    public async Task EveryLabelNamesTheAccountSoTwoInboxesCanBeToldApart()
    {
        // Messages in Work's Archive, offered both accounts' Inboxes: the labels differ only by account.
        var (vm, _, _) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, "Archive", "1")], Folder(WorkId, "INBOX"));
        // Home filed its own message; a move across accounts needs the original downloaded, which this stub cannot do.
        await vm.MoveSelectedMessagesToFolderAsync([Message(HomeId, "Archive", "2")], Folder(HomeId, "INBOX"));

        var labels = Labels(vm, Message(WorkId, "Archive"));

        Assert.Equal<string>(["Inbox in Home", "Inbox in Work"], labels);
    }

    [Fact]
    public async Task NestedFoldersShowTheirPath()
    {
        var (vm, _, _) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId)], Folder(WorkId, "Projects/2026"));

        Assert.Equal<string>(["Projects/2026 in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task TheFolderTheMessagesAreAlreadyInIsNotOffered()
    {
        var (vm, _, _) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Travel"));

        Assert.Equal<string>(["Travel in Work"], Labels(vm, Message(WorkId, "Archive")));
        // Spread over two folders, neither is where all of them already are.
        Assert.Equal<string>(["Travel in Work", "Archive in Work"],
                     Labels(vm, Message(WorkId, "Archive", "3"), Message(WorkId, "INBOX", "4")));
    }

    [Fact]
    public async Task AnotherAccountsFoldersAreOfferedOnlyWhenThatAccountCanTakeTheMessages()
    {
        // The same rule as the folder picker: a Microsoft 365 account would file a message from
        // elsewhere as a draft, so its folders are offered only for its own messages.
        var (vm, _, mail) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(HomeId, id: "1")], Folder(HomeId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Archive"));

        Assert.Equal<string>(["Archive in Work", "Archive in Home"], Labels(vm, Message(WorkId)));

        mail.Appendable.Remove(HomeId);
        Assert.Equal<string>(["Archive in Work"], Labels(vm, Message(WorkId)));
        Assert.Equal<string>(["Archive in Work", "Archive in Home"], Labels(vm, Message(HomeId)));
    }

    [Fact]
    public async Task AFolderThatNoLongerExistsIsNotOffered()
    {
        var (vm, config, _) = await MakeVmAsync();
        var cfg = config.Load();
        cfg.Accounts[WorkId] = new AccountOverrideConfig
        {
            RecentFolders = [new("Projects/2019", DateTime.UtcNow), new("Archive", DateTime.UtcNow.AddMinutes(-1))],
        };
        config.Save(cfg);

        Assert.Equal<string>(["Archive in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task AFailedMoveIsNotRemembered()
    {
        var (vm, config, mail) = await MakeVmAsync();
        mail.Fail = true;

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId)], Folder(WorkId, "Archive"));

        Assert.Contains("Failed to move", vm.StatusText, StringComparison.Ordinal);
        Assert.Empty(vm.RecentDestinationsFor([Message(WorkId)]));
        Assert.False(config.Load().Accounts.TryGetValue(WorkId, out var ovr) && ovr.RecentFolders.Count > 0);
    }

    [Fact]
    public async Task AVirtualFolderIsNeverRemembered()
    {
        var (vm, config, _) = await MakeVmAsync();
        var allMail = new MailFolderModel
        {
            AccountId = WorkId, FullName = MainViewModel.AccountMailPrefix + WorkId, DisplayName = "All Mail",
        };

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId)], allMail);

        Assert.DoesNotContain(config.Load().Accounts.Values, o => o.RecentFolders.Count > 0);
    }

    [Fact]
    public async Task TheSettingCapsHowManyAreOffered()
    {
        var (vm, config, _) = await MakeVmAsync();
        foreach (var name in new[] { "Archive", "Receipts", "Travel", "Projects/2026" })
            await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: name)], Folder(WorkId, name));

        config.Load().RecentFolderCount = 2;

        Assert.Equal<string>(["Projects/2026 in Work", "Travel in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task SetToZeroNothingIsOfferedOrRemembered()
    {
        var (vm, config, _) = await MakeVmAsync();
        config.Load().RecentFolderCount = 0;

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId)], Folder(WorkId, "Archive"));

        Assert.Empty(vm.RecentDestinationsFor([Message(WorkId)]));
        Assert.Empty(config.Load().Accounts[WorkId].RecentFolders);
        // The picker's own memory (#515) is unaffected.
        Assert.Equal("Archive", config.Load().Accounts[WorkId].LastMoveFolder);
    }

    [Fact]
    public async Task NoMessagesNothingIsOffered()
    {
        var (vm, _, _) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId)], Folder(WorkId, "Archive"));

        Assert.Empty(vm.RecentDestinationsFor([]));
    }

    [Fact]
    public async Task TheListSurvivesARestart()
    {
        var dir     = Path.Combine(Path.GetTempPath(), $"QM-Recent-{Guid.NewGuid():N}");
        var profile = new ProfileContext(dir);
        try
        {
            var (vm, _, _) = await MakeVmAsync(new ConfigService(profile));
            await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
            await vm.CopySelectedMessagesToFolderAsync([Message(HomeId, id: "2")], Folder(HomeId, "Archive"));

            var (restarted, _, _) = await MakeVmAsync(new ConfigService(profile));

            Assert.Equal<string>(["Archive in Home", "Archive in Work"], Labels(restarted, Message(WorkId)));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    // ── RecentFolderList ─────────────────────────────────────────────────────

    [Fact]
    public void EachAccountKeepsAtMostTheLimit()
    {
        var list = new List<RecentFolderUse>();
        var t = new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < ConfigModel.RecentFolderLimit + 5; i++)
            RecentFolderList.Record(list, $"F{i}", t.AddMinutes(i));

        Assert.Equal(ConfigModel.RecentFolderLimit, list.Count);
        Assert.Equal($"F{ConfigModel.RecentFolderLimit + 4}", list[0].FullName);
        Assert.DoesNotContain(list, r => r.FullName == "F0");
    }

    // ── config.ini ───────────────────────────────────────────────────────────

    [Fact]
    public void TheConfigFileRoundTripsTheListInOrder()
    {
        var dir     = Path.Combine(Path.GetTempPath(), $"QM-Recent-{Guid.NewGuid():N}");
        var profile = new ProfileContext(dir);
        try
        {
            var used = new DateTime(2026, 12, 11, 9, 30, 15, DateTimeKind.Utc);
            var service = new ConfigService(profile);
            var cfg = service.Load();
            cfg.RecentFolderCount = 15;
            cfg.Accounts[WorkId] = new AccountOverrideConfig
            {
                RecentFolders =
                [
                    new("Clients|Acme", used),          // a '|' in a name survives: only the first one splits
                    new("Projects/2026", used.AddHours(-1)),
                    new("INBOX", used.AddDays(-3)),
                ],
            };
            service.Save(cfg);

            var reloaded = new ConfigService(profile).Load();

            Assert.Equal(15, reloaded.RecentFolderCount);
            Assert.Equal(cfg.Accounts[WorkId].RecentFolders, reloaded.Accounts[WorkId].RecentFolders);
            Assert.All(reloaded.Accounts[WorkId].RecentFolders, r => Assert.Equal(DateTimeKind.Utc, r.UsedUtc.Kind));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("")]
    [InlineData("Archive")]                       // no time
    [InlineData("|Archive")]                      // empty time
    [InlineData("2026-12-11T09:30:15.0000000Z|")] // no folder
    [InlineData("yesterday|Archive")]             // not a time
    public void AMalformedLineIsSkipped(string value)
    {
        Assert.Null(ConfigService.ParseRecentFolder(value));
    }

    [Theory]
    [InlineData("25", ConfigModel.RecentFolderLimit)]
    [InlineData("-3", 0)]
    [InlineData("seven", ConfigModel.DefaultRecentFolderCount)]
    public void TheCountIsKeptInRange(string written, int expected)
    {
        var dir     = Path.Combine(Path.GetTempPath(), $"QM-Recent-{Guid.NewGuid():N}");
        var profile = new ProfileContext(dir);
        try
        {
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "config.ini"), $"[global]\nRecentFolderCount = {written}\n");

            Assert.Equal(expected, new ConfigService(profile).Load().RecentFolderCount);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    /// <summary>Counts saves, so a test can tell a filing that rewrote config.ini from one that did not.</summary>
    private sealed class CountingConfig : IConfigService
    {
        private ConfigModel _config = new();
        public int Saves { get; private set; }
        public ConfigModel Load() => _config;
        public void Save(ConfigModel config) { _config = config; Saves++; }
    }

    [Fact]
    public async Task FilingAgainToTheNewestFolderDoesNotRewriteTheConfig()
    {
        var config = new CountingConfig();
        var (vm, _, _) = await MakeVmAsync(config);

        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        var afterFirst = config.Saves;
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Archive"));

        Assert.Equal(afterFirst, config.Saves);

        // Somewhere else is a change, and so is coming back to Archive after it.
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "3")], Folder(WorkId, "Travel"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "4")], Folder(WorkId, "Archive"));
        Assert.Equal(afterFirst + 2, config.Saves);
        Assert.Equal<string>(["Archive in Work", "Travel in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task AnotherAccountsNewerUseMakesTheSameFolderNewsAgain()
    {
        // Work's Archive is top of Work's own list, but Home has filed since: filing to Work's Archive
        // must move it back above Home's, not be skipped as "already newest".
        var (vm, _, _) = await MakeVmAsync();
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(HomeId, id: "2")], Folder(HomeId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "3")], Folder(WorkId, "Archive"));

        Assert.Equal<string>(["Archive in Work", "Archive in Home"], Labels(vm, Message(WorkId)));
    }

    // ── Results are spoken once ──────────────────────────────────────────────

    /// <summary>
    /// A copy's result was put in the status bar, whose change is spoken (as Status), and then
    /// announced again (as Result): said twice with status announcements on. It is now said once, at
    /// once, as a Result, with the status bar text set silently. And every time: the same result
    /// twice in a row is said twice, which a change-driven status announcement could not do (#1233).
    /// </summary>
    [Theory]
    [InlineData("copy")]
    [InlineData("copy-already-there")]
    [InlineData("move-already-there")]
    public async Task AFilingResultIsSpokenOnceAsAResultEveryTime(string what)
    {
        var (vm, _, _) = await MakeVmAsync();
        var spoken = new List<(string Text, AnnouncementCategory Category)>();
        var statusCategories = new List<AnnouncementCategory>();
        vm.AnnouncementRequested += (_, a) => spoken.Add(a);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.StatusText)) statusCategories.Add(vm.StatusAnnouncementCategory);
        };

        async Task Run(string id)
        {
            switch (what)
            {
                case "copy":
                    await vm.CopySelectedMessagesToFolderAsync([Message(WorkId, id: id)], Folder(WorkId, "Archive"));
                    break;
                case "copy-already-there":
                    await vm.CopySelectedMessagesToFolderAsync([Message(WorkId, "Archive", id)], Folder(WorkId, "Archive"));
                    break;
                default:
                    await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, "Archive", id)], Folder(WorkId, "Archive"));
                    break;
            }
        }

        await Run("1");
        var result = Assert.Single(spoken);
        Assert.Equal(AnnouncementCategory.Result, result.Category);
        Assert.Equal(vm.StatusText, result.Text);
        Assert.Equal(AnnouncementCategory.Silent, statusCategories[^1]);

        await Run("2");
        Assert.Equal(2, spoken.Count);
        Assert.Equal(result.Text, spoken[1].Text);
    }

    // ── Settings: Clear Recent Folders ───────────────────────────────────────

    [Fact]
    public async Task ClearRecentFoldersAsksThenEmptiesEveryAccountsList()
    {
        var config = new CountingConfig();
        var (vm, _, _) = await MakeVmAsync(config);
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        await vm.MoveSelectedMessagesToFolderAsync([Message(HomeId, id: "2")], Folder(HomeId, "Archive"));

        var settings = new SettingsViewModel(config, new StubCommandRegistry());
        var said = new List<string>();
        settings.RecentFoldersResultAnnounced += said.Add;

        // Declined: nothing changes, nothing is said, nothing is written.
        string? asked = null;
        settings.ConfirmRequested = (q, _) => { asked = q; return false; };
        var saves = config.Saves;
        settings.ClearRecentFoldersCommand.Execute(null);
        Assert.Contains("every account", asked, StringComparison.Ordinal);
        Assert.Equal(2, Labels(vm, Message(WorkId)).Count);
        Assert.Empty(said);
        Assert.Equal(saves, config.Saves);

        // Confirmed: both lists are emptied and saved at once; the count setting is left alone.
        settings.ConfirmRequested = (_, _) => true;
        settings.ClearRecentFoldersCommand.Execute(null);
        Assert.Empty(vm.RecentDestinationsFor([Message(WorkId)]));
        Assert.All(config.Load().Accounts.Values, o => Assert.Empty(o.RecentFolders));
        Assert.Equal(saves + 1, config.Saves);
        Assert.Equal(ConfigModel.DefaultRecentFolderCount, config.Load().RecentFolderCount);
        Assert.Equal<string>(["Recent folders cleared."], said);

        // Nothing left: says so without asking.
        settings.ConfirmRequested = (_, _) => throw new InvalidOperationException("should not ask");
        settings.ClearRecentFoldersCommand.Execute(null);
        Assert.Equal("There are no recent folders to clear.", said[^1]);
    }

    private sealed class FailingSaveConfig : IConfigService
    {
        private readonly ConfigModel _config = new();
        public bool Fail { get; set; }
        public ConfigModel Load() => _config;
        public void Save(ConfigModel config) { if (Fail) throw new IOException("disk full"); }
    }

    [Fact]
    public async Task AFailedClearPutsTheListsBack()
    {
        var config = new FailingSaveConfig();
        var (vm, _, _) = await MakeVmAsync(config);
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        var settings = new SettingsViewModel(config, new StubCommandRegistry()) { ConfirmRequested = (_, _) => true };
        var said = new List<string>();
        settings.RecentFoldersResultAnnounced += said.Add;

        config.Fail = true;
        settings.ClearRecentFoldersCommand.Execute(null);

        Assert.StartsWith("Couldn't clear the recent folders.", said[^1], StringComparison.Ordinal);
        Assert.Equal<string>(["Archive in Work"], Labels(vm, Message(WorkId)));
    }

    [Fact]
    public async Task AfterClearingTheNextFilingStartsTheListAgain()
    {
        var config = new CountingConfig();
        var (vm, _, _) = await MakeVmAsync(config);
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "1")], Folder(WorkId, "Archive"));
        var settings = new SettingsViewModel(config, new StubCommandRegistry()) { ConfirmRequested = (_, _) => true };
        settings.ClearRecentFoldersCommand.Execute(null);

        // Archive again: no longer "already the newest", so it is recorded.
        await vm.MoveSelectedMessagesToFolderAsync([Message(WorkId, id: "2")], Folder(WorkId, "Archive"));

        Assert.Equal<string>(["Archive in Work"], Labels(vm, Message(WorkId)));
    }
}
