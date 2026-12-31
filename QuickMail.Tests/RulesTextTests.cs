using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services.Graph;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The text the Rules Manager and the rule editor build from Strings.resx (#1313, phase 2): status lines,
/// results, rule rows and details, Save errors and the editor's notices. Each was English composed inline,
/// often from pieces or with an inline plural. UnifiedRulesViewModelTests, UnifiedRuleRowTests and the
/// other rule tests still pin most of the English word for word; these pin the plural choices and the
/// sentences rebuilt from whole strings, and read the text under the pseudo-language so none of it can go
/// back to being fixed in English. Windowless: static members, models and view models only.
/// </summary>
public class RulesTextTests
{
    // Runs code in a UI language with US English formats, then puts both cultures back. They are per
    // thread (async-local), so parallel tests are unaffected.
    private static T With<T>(string uiCulture, Func<T> body)
    {
        var (ui, fmt) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(uiCulture);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (ui, fmt); }
    }

    private static T English<T>(Func<T> body) => With("en-US", body);

    private static T Pseudo<T>(Func<T> body) => With(UiLanguage.PseudoLocale, body);

    // User data here is digits only: HasEnglishOutsideStrings counts any letter outside our strings.
    private static void AssertTranslated(string text)
    {
        Assert.Contains(UiLanguage.PseudoOpen, text);
        Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    private static UnifiedRuleRow Server(string name = "1", bool enabled = true) =>
        UnifiedRuleRow.ForServer(new ServerRuleModel { DisplayName = name, IsEnabled = enabled });

    private static UnifiedRuleRow Client(string name = "2") =>
        UnifiedRuleRow.ForClient(new MailRule { Name = name, IsEnabled = true });

    private static readonly bool[] BothWays = [true, false];

    private static ExistingMailRunReport Report(int inspected, params ExistingMailRuleResult[] rules) => new(inspected, rules, []);

    // ── Status line counts ────────────────────────────────────────────────

    [Theory]
    [InlineData(1, 0, true, "1 rule: 1 on server, 0 on client.")]
    [InlineData(1, 1, true, "2 rules: 1 on server, 1 on client.")]
    [InlineData(0, 1, false, "1 rule.")]
    [InlineData(0, 3, false, "3 rules.")]
    [InlineData(0, 0, false, "No rules yet.")]
    public void TheCountSentenceCountsEachKind(int server, int client, bool supportsServer, string expected)
    {
        var rows = Enumerable.Range(0, server).Select(_ => Server()).Concat(Enumerable.Range(0, client).Select(_ => Client())).ToList();
        Assert.Equal(expected, English(() => UnifiedRulesViewModel.CountSentence(rows, supportsServer)));
    }

    [Theory]
    [InlineData(true, 0, "Couldn't load server-side rules: down. No client-side rules. This account supports server-side and client-side rules.")]
    [InlineData(true, 1, "Couldn't load server-side rules: down. 1 client-side rule. This account supports server-side and client-side rules.")]
    [InlineData(true, 2, "Couldn't load server-side rules: down. 2 client-side rules. This account supports server-side and client-side rules.")]
    [InlineData(false, 1, "Couldn't load client-side rules: down. 1 server-side rule. This account supports server-side and client-side rules.")]
    public void AFailedHalfCountsOnlyTheHalfThatLoaded(bool serverFailed, int loaded, string expected)
    {
        var rows = Enumerable.Range(0, loaded).Select(_ => serverFailed ? Client() : Server()).ToList();
        var failure = serverFailed ? "Couldn't load server-side rules: down" : "Couldn't load client-side rules: down";
        Assert.Equal(expected, English(() => UnifiedRulesViewModel.BuildStatus(rows, [failure], supportsServerRules: true,
            serverLoadFailed: serverFailed, clientLoadFailed: !serverFailed)));
    }

    [Fact]
    public void TwoFailuresAreTwoSentencesThenTheMode() =>
        Assert.Equal("A. B. This account supports client-side rules only.",
            English(() => UnifiedRulesViewModel.BuildStatus([], ["A", "B"], supportsServerRules: false)));

    [Fact]
    public void TheStatusLineIsReadInTheUiLanguage() => Pseudo(() =>
    {
        AssertTranslated(UnifiedRulesViewModel.CountSentence([Server(), Client()], supportsServer: true));
        AssertTranslated(UnifiedRulesViewModel.BuildStatus([Server()], [], supportsServerRules: true));
        AssertTranslated(UnifiedRulesViewModel.BuildStatus([], [], supportsServerRules: false));
        AssertTranslated(UnifiedRulesViewModel.BuildStatus([Client()], [Strings.RulesVm_ServerLoadFailed.Replace("{0}", "1")],
            supportsServerRules: true, serverLoadFailed: true));
        return 0;
    });

    // ── Test and Run on Existing Mail ───────────────────────────────────────

    [Theory]
    [InlineData(1, 1, "This rule would match the only message in the message list for the Work account.")]
    [InlineData(0, 1, "This rule would not match the only message in the message list for the Work account.")]
    [InlineData(0, 2, "This rule would match 0 of the 2 messages in the message list for the Work account.")]
    [InlineData(3, 1200, "This rule would match 3 of the 1,200 messages in the message list for the Work account.")]
    public void TestSaysHowManyOfTheListMatch(int matched, int total, string expected) =>
        Assert.Equal(expected, English(() => UnifiedRulesViewModel.DescribeTest(UnifiedRulesViewModel.AccountPhrase("Work"), matched, total)));

    [Theory]
    [InlineData("Work", "the Work account")]
    [InlineData("Work Account", "the Work Account")]
    [InlineData("", "this account")]
    public void TheAccountPhraseDoesNotSayAccountTwice(string label, string expected) =>
        Assert.Equal(expected, English(() => UnifiedRulesViewModel.AccountPhrase(label)));

    [Theory]
    [InlineData(1, "There are no stored Inbox messages for the Work account, so there was nothing to run the rule on.")]
    [InlineData(2, "There are no stored Inbox messages for the Work account, so there was nothing to run the rules on.")]
    public void NothingStoredSaysRuleOrRules(int rules, string expected) =>
        Assert.Equal(expected, English(() => UnifiedRulesViewModel.DescribeRunOnExisting("the Work account",
            Report(0, Enumerable.Range(0, rules).Select(i => new ExistingMailRuleResult($"R{i}", 0, 0)).ToArray()))));

    [Fact]
    public void ARuleThatFailedSaysSoAndPointsAtTheLog() =>
        Assert.Equal("Ran the Receipts rule on 10 stored Inbox messages for the Work account. "
                     + "It moved 2 messages, deleted 1 and failed on 1. The log says why.",
            English(() => UnifiedRulesViewModel.DescribeRunOnExisting("the Work account",
                Report(10, new ExistingMailRuleResult("Receipts", 2, 1, 1)))));

    [Fact]
    public void AFirstCountOfOneTakesTheSingularNoun() =>
        Assert.Equal("Ran 1 rule on 1 stored Inbox message for the Work account. It failed on 1 message. The log says why.",
            English(() => UnifiedRulesViewModel.DescribeRunOnExisting("the Work account",
                Report(1, new ExistingMailRuleResult("", 0, 0, 1)))));

    [Fact]
    public void RulesThatOnlyFailedAreListedAfterNoneOfThem() =>
        Assert.Equal("Ran 2 rules on 5 stored Inbox messages for the Work account. None of them moved or deleted any messages: "
                     + "A failed on 1; B failed on 2. The log says why.",
            English(() => UnifiedRulesViewModel.DescribeRunOnExisting("the Work account",
                Report(5, new ExistingMailRuleResult("A", 0, 0, 1), new ExistingMailRuleResult("B", 0, 0, 2)))));

    [Fact]
    public void OneOtherRuleIsSingular()
    {
        var rules = Enumerable.Range(1, UnifiedRulesViewModel.MaxRulesNamedInRunReport + 1)
            .Select(i => new ExistingMailRuleResult($"R{(char)('a' + i)}", 1, 0)).ToArray();
        Assert.EndsWith("; 1 other rule moved 1.", English(() => UnifiedRulesViewModel.DescribeRunOnExisting("the Work account", Report(9, rules))));
    }

    [Fact]
    public void TestAndRunOnExistingAreReadInTheUiLanguage() => Pseudo(() =>
    {
        var account = UnifiedRulesViewModel.AccountPhrase("12");
        AssertTranslated(account);
        AssertTranslated(UnifiedRulesViewModel.AccountPhrase(""));
        AssertTranslated(UnifiedRulesViewModel.DescribeTest(account, 1, 1));
        AssertTranslated(UnifiedRulesViewModel.DescribeTest(account, 0, 1));
        AssertTranslated(UnifiedRulesViewModel.DescribeTest(account, 2, 5));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, ExistingMailRunReport.NoInbox));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, ExistingMailRunReport.Empty));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(0, new ExistingMailRuleResult("1", 0, 0))));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(9, new ExistingMailRuleResult("1", 0, 0))));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(9, new ExistingMailRuleResult("", 2, 3, 1))));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(9, new("1", 2, 0), new("2", 0, 0))));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(9, new("1", 0, 0), new("2", 0, 0))));
        var many = Enumerable.Range(1, UnifiedRulesViewModel.MaxRulesNamedInRunReport + 2).Select(i => new ExistingMailRuleResult("", i, 1, 1)).ToArray();
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(90, many)));
        AssertTranslated(UnifiedRulesViewModel.DescribeRunOnExisting(account, Report(90, new("1", 0, 0, 1), new("2", 0, 0, 1))));
        return 0;
    });

    // ── Rule rows and the detail box ────────────────────────────────────────

    private static ServerRuleModel FullServerRule() => new()
    {
        DisplayName = "1",
        SenderContains = "2", SubjectContains = "3", BodyOrSubjectContains = "4", BodyContains = "5",
        FromAddresses = [new RuleRecipient("6"), new RuleRecipient("7")],
        SentToAddresses = [new RuleRecipient("8")],
        SentToMe = true, SentOnlyToMe = true, HasAttachments = true, Importance = "high",
        MoveToFolderId = "9", CopyToFolderId = "10", CopyToFolderName = "11", MarkAsRead = true, MarkImportance = "low",
        Delete = true, ForwardTo = [new RuleRecipient("12")], StopProcessingRules = true,
        IsReadOnly = true, HasError = true, IsFullyEditable = false, UnsupportedFields = ["13"],
    };

    [Fact]
    public void AServerRulesImportanceIsShownAsItsWordAndStoredAsGraphsValue()
    {
        var rule = new ServerRuleModel { DisplayName = "VIP", Importance = "high", MarkImportance = "low" };
        Assert.Equal("If importance is high → set importance to low", English(rule.OneLineSummary));
        Assert.Equal("high", rule.Importance);
        Assert.Equal("normal", English(() => ServerRuleModel.ImportanceWord("normal")));
        Assert.Equal("Urgent", English(() => ServerRuleModel.ImportanceWord("Urgent")));
    }

    [Fact]
    public void AServerRulesDetailKeepsItsLines() =>
        Assert.Equal(
            string.Join(Environment.NewLine,
                "Archive (disabled)",
                "Applies when: all messages",
                "Does:",
                "move to another folder;",
                "mark as read",
                "Note:",
                "This rule marks messages as read, which Outlook Classic treats as a client-side action, so Outlook Classic may not show it. "
                + "To save changes to it here, edit it and clear Mark as read."),
            English(() => new ServerRuleModel { DisplayName = "Archive", IsEnabled = false, MoveToFolderId = "x", MarkAsRead = true }.DetailText()));

    [Fact]
    public void RowsAndDetailsAreReadInTheUiLanguage() => Pseudo(() =>
    {
        var server = FullServerRule();
        AssertTranslated(server.ToString());
        AssertTranslated(server.OneLineSummary());
        foreach (var line in server.DetailText().Split(Environment.NewLine)) AssertTranslated(line);
        AssertTranslated(new ServerRuleModel().ToString());
        AssertTranslated(new ServerRuleModel { MarkAsRead = true }.DetailText().Split(Environment.NewLine)[^1]);

        var row = UnifiedRuleRow.ForServer(server, showFieldLabels: true);
        AssertTranslated(row.RowText);

        var client = new MailRule
        {
            Name = "",
            IsEnabled = false,
            FromContains = "1@2.3",
            UseSenderCondition = true, SenderContains = "4",
            ToContains = "5",
            UseSubjectCondition = true, SubjectContains = "6", SubjectAlsoMatchesBody = true,
            UseBodyCondition = true, BodyContains = "7",
            MustHaveAttachments = true,
            Actions = [RuleAction.MarkAsRead, RuleAction.MarkAsUnread, RuleAction.CopyToFolder, RuleAction.MoveToFolder, RuleAction.Delete, RuleAction.PlaySound],
        };
        foreach (var opaque in BothWays)
        {
            var clientRow = UnifiedRuleRow.ForClient(client, showFieldLabels: opaque, folderIsOpaque: opaque);
            AssertTranslated(clientRow.RowText);
            foreach (var line in clientRow.DetailText.Split(Environment.NewLine)) AssertTranslated(line);
        }
        AssertTranslated(UnifiedRuleRow.ForClient(new MailRule { Name = "1" }).DetailText.Split(Environment.NewLine)[^1]);
        return 0;
    });

    // ── The rule editor ──────────────────────────────────────────────────────

    [Fact]
    public void TheEditorsErrorsAreSentencesSaidOneAfterAnother()
    {
        var vm = ServerRuleEditorViewModel.ForNew();
        vm.Name = "R";
        vm.SentToAddresses = "\"Open <a@b.c>";   // switched off, so not checked
        vm.ForwardTo = "Name <>";
        vm.MarkAsRead = true;
        vm.MarkAsUnread = true;
        vm.Delete = true;
        string? said = null;
        vm.AnnouncementRequested += (text, _) => said = text;

        Assert.False(English(vm.Validate));
        Assert.Equal("Forward to has an entry with no address.", vm.AddressError);
        Assert.Equal("Choose Mark as read or Mark as unread, not both. "
                     + "Move, Copy and Delete need at least one condition, or the rule acts on every message.", vm.ActionsError);
        Assert.Equal(vm.AddressError + " " + vm.ActionsError, said);
    }

    [Fact]
    public void AnAddressProblemNamesItsBox()
    {
        var vm = ServerRuleEditorViewModel.ForNew();
        vm.Name = "R";
        vm.MarkAsRead = true;
        vm.UseFromAddresses = true;
        vm.FromAddresses = "\"Open <a@b.c>";
        vm.UseSentToAddresses = true;
        vm.SentToAddresses = "Name <>";
        Assert.False(English(vm.Validate));
        Assert.Equal("From any of these addresses has a quotation mark or < that is never closed. "
                     + "Sent to any of these addresses has an entry with no address.", vm.AddressError);
    }

    [Fact]
    public void TheImportanceChoicesFollowTheUiLanguage()
    {
        Assert.Equal(["Not set", "Low", "Normal", "High"], English(() => ServerRuleEditorViewModel.ImportanceOptions.Select(o => o.ToString()).ToArray()));
        Pseudo(() =>
        {
            foreach (var option in ServerRuleEditorViewModel.ImportanceOptions) AssertTranslated(option.ToString());
            return 0;
        });
        Assert.Equal([null, "low", "normal", "high"], ServerRuleEditorViewModel.ImportanceOptions.Select(o => o.Value).ToArray());
    }

    [Fact]
    public void TheEditorIsReadInTheUiLanguage() => Pseudo(() =>
    {
        AssertTranslated(ServerRuleEditorViewModel.ForNew().Title);
        AssertTranslated(ServerRuleEditorViewModel.ForEdit(new ServerRuleModel { DisplayName = "1" }).Title);

        var empty = ServerRuleEditorViewModel.ForNew();
        empty.UseSentToAddresses = true;
        empty.SentToAddresses = "\"1";
        empty.MoveToFolder = true;
        empty.CopyToFolder = true;
        Assert.False(empty.Validate());
        AssertTranslated(empty.NameError);
        AssertTranslated(empty.FolderError);
        AssertTranslated(empty.AddressError);
        AssertTranslated(empty.MoveToFolderButtonName);
        AssertTranslated(empty.CopyToFolderButtonName);
        empty.MoveToFolderName = "1";
        empty.CopyToFolderName = "2";
        AssertTranslated(empty.MoveToFolderButtonName);
        AssertTranslated(empty.CopyToFolderButtonName);

        var nothing = ServerRuleEditorViewModel.ForNew();
        nothing.Name = "1";
        Assert.False(nothing.Validate());
        AssertTranslated(nothing.ActionsError);

        var unread = ServerRuleEditorViewModel.ForNew();
        unread.Name = "1";
        unread.SubjectContains = "2";
        unread.UseSubjectContains = true;
        unread.MarkAsUnread = true;
        unread.Delete = true;
        Assert.False(unread.Validate());
        AssertTranslated(unread.ActionsError);

        var clientOnlyAccount = ServerRuleEditorViewModel.ForNew();
        clientOnlyAccount.AccountSupportsServerRules = false;
        AssertTranslated(clientOnlyAccount.ServerOnlyOptionsDisabledReason);
        var clientRule = ServerRuleEditorViewModel.ForEditClient(new MailRule { Name = "1" });
        AssertTranslated(clientRule.ServerOnlyOptionsDisabledReason);

        var marksRead = ServerRuleEditorViewModel.ForEdit(new ServerRuleModel { DisplayName = "1", MarkAsRead = true });
        AssertTranslated(marksRead.ServerMarkAsReadNotice);
        marksRead.StopProcessingRules = true;
        AssertTranslated(marksRead.ServerMarkAsReadNotice);
        AssertTranslated(marksRead.ServerEditError!);

        // Each Save refusal: a client-only option with a server-only one, each on its own, and the client
        // model's limits.
        var both = ServerRuleEditorViewModel.ForNew();
        both.MarkAsUnread = true;
        both.SentToMe = true;
        both.StopProcessingRules = true;
        both.SelectedImportance = ServerRuleEditorViewModel.ImportanceOptions[1];
        both.SelectedMarkImportance = ServerRuleEditorViewModel.ImportanceOptions[2];
        both.SentOnlyToMe = true;
        both.ForwardTo = "1@2.3";
        AssertTranslated(both.Classify(accountSupportsServerRules: true).ConflictError!);
        AssertTranslated(both.Classify(accountSupportsServerRules: false).ConflictError!);

        var limits = ServerRuleEditorViewModel.ForNew();
        limits.MarkAsRead = true;
        limits.PlaySound = true;
        limits.MoveToFolder = true;
        limits.Delete = true;
        limits.UseSubjectContains = true;
        limits.SubjectContains = "1";
        limits.UseBodyOrSubjectContains = true;
        limits.BodyOrSubjectContains = "2";
        AssertTranslated(limits.Classify(accountSupportsServerRules: true).ConflictError!);
        AssertTranslated(limits.Classify(accountSupportsServerRules: false).ConflictError!);

        var editedClient = ServerRuleEditorViewModel.ForEditClient(new MailRule { Name = "1" });
        editedClient.MoveToFolder = true;
        editedClient.Delete = true;
        AssertTranslated(editedClient.ClientEditError!);
        editedClient.Delete = false;
        editedClient.SentToMe = true;
        AssertTranslated(editedClient.ClientEditError!);
        return 0;
    });

    // ── Graph rules QuickMail can't edit ─────────────────────────────────────

    private static ServerRuleModel Mapped(string conditions, string actions) =>
        ServerRuleMapper.ToModel(JsonSerializer.Deserialize<GraphMessageRule>(
            $$"""{ "id": "1", "displayName": "1", "conditions": {{{conditions}}}, "actions": {{{actions}}}, "exceptions": { "headerContains": ["1"] } }""")!);

    [Fact]
    public void WhatQuickMailCantEditIsNamedInTheUiLanguage()
    {
        const string conditions = """ "isSigned": true, "subjectContains": ["1", "2"], "fromAddresses": [{ "emailAddress": { "name": "1" } }] """;
        const string actions = """ "redirectTo": [{ "emailAddress": { "address": "1@2.3" } }], "someNewAction": true """;
        Assert.Equal(["signed", "subject contains (multiple values)", "from addresses (an entry QuickMail can't represent)",
                      "redirect to", "some new action", "exceptions"],
            English(() => Mapped(conditions, actions).UnsupportedFields.ToArray()));

        // The log names them by Graph's own names, whatever the UI language.
        string[] graphNames = ["isSigned", "subjectContains (multiple values)", "fromAddresses (unrepresentable entry)",
                               "redirectTo", "someNewAction", "exceptions"];
        Assert.Equal(graphNames, Pseudo(() => Mapped(conditions, actions).UnsupportedGraphNames.ToArray()));

        Pseudo(() =>
        {
            var fields = Mapped(conditions, actions).UnsupportedFields;
            // The last but one is Graph's own name for an action QuickMail doesn't know, split into words.
            foreach (var field in fields.Where(f => f != "some new action")) AssertTranslated(field);
            return 0;
        });
    }

    // ── Source scan ────────────────────────────────────────────────────────

    [Theory]
    [InlineData("UnifiedRulesWindow.xaml.cs", 9)]
    [InlineData("ServerRuleEditorWindow.xaml.cs", 0)]
    public void TheWindowsCodeTypesNoEnglishIntoTitlesDescriptionsOrAnnouncements(string file, int commands)
    {
        // The palette titles, their descriptions and the announcements come from Strings.resx; a string
        // literal in any of them would be English in every language.
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", "Views", file));
        var literal = new Regex(@"(?:title:|description:|Title\s*=|Announce\(this,)\s*[$@]*""");
        var found = literal.Matches(source).Select(m => m.Value).ToList();
        Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(", ", found));
        Assert.True(Regex.Count(source, @"title:\s*Strings\.") >= commands, "The scan is not seeing the command registrations.");
    }
}
