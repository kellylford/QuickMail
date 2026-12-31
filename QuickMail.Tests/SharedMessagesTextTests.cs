using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using QuickMail.Helpers;
using QuickMail.Models;
using QuickMail.Resources;
using QuickMail.Services;
using QuickMail.ViewModels;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// Text the whole app shares, now from Strings.resx (#1313): saved and printed messages, Save and
/// Print outcomes, list row speech and its field words, folder, account and Outbox names, tabs and
/// notifications. The English word for word, the plural choices, the pseudo-language reading, and a
/// scan of the source files for English typed into them. Windowless: only models, helpers, static
/// methods and the source files are used.
/// </summary>
public class SharedMessagesTextTests
{
    // English, and numbers as en-US writes them, whatever this machine's settings are.
    private static T English<T>(Func<T> body) => InCultures("en-US", "en-US", body);

    private static T Pseudo<T>(Func<T> body) => InCultures(UiLanguage.PseudoLocale, "en-US", body);

    private static T InCultures<T>(string ui, string format, Func<T> body)
    {
        var (oldUi, oldFormat) = (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture);
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(format);
        try { return body(); }
        finally { (CultureInfo.CurrentUICulture, CultureInfo.CurrentCulture) = (oldUi, oldFormat); }
    }

    private static readonly MessageSaveContext Context =
        new("Work", "Inbox", null, new DateTimeOffset(2026, 9, 18, 9, 5, 0, TimeSpan.Zero));

    private static MailMessageDetail Detail(string subject, params AttachmentModel[] attachments)
    {
        var d = new MailMessageDetail
        {
            MessageId = "42", Subject = subject, From = "a@example.com", To = "b@example.com",
            PlainTextBody = "", HtmlBody = "<p>x</p>", IsRead = false, IsReplied = true,
            Date = new DateTimeOffset(2026, 9, 17, 14, 32, 0, TimeSpan.Zero),
        };
        d.Attachments.AddRange(attachments);
        return d;
    }

    private static string RowSpeech(RowKind kind, object?[] values, params RowFieldSetting[] layout) =>
        RowSpeechBuilder.Build(kind, values, layout);

    private static RowFieldSetting On(string id, string? word = null, SpeakMode mode = SpeakMode.WhenTrue) =>
        new() { Id = id, Enabled = true, Word = word, SpeakMode = mode };

    // Conversation rows in catalog order: subject, count, sender, flag, hasunread, preview, date, unreadcount, unreadoftotal.
    private static object?[] Conversation(int count, int unread, int total) =>
        ["", count, "", "", unread > 0, "", "", unread, new UnreadTally(unread, total)];

    [Fact]
    public void SavingAndPrintingKeepTheirEnglish()
    {
        var texts = English(() => new[]
        {
            SenderList.Describe(Enumerable.Range(1, 12).Select(i => $"s{i}").ToList()),
            SenderList.Describe(Enumerable.Range(1, 13).Select(i => $"s{i}").ToList()),
            MessageExport.StatusText(new MailMessageSummary { IsRead = true, FlagId = "f", FlagName = "Follow up", IsReplied = true, IsForwarded = true }, "Follow up"),
            MessageExport.StatusText(new MailMessageSummary { IsRead = false, FlagId = "f" }, null),
            MessageExport.BuildFileName(new MailMessageSummary { Subject = "", From = "" }, MessageSaveFormat.Eml),
            MessageSaver.ExplainOriginalFailure(1, 1, "R.", 0),
            MessageSaver.ExplainOriginalFailure(3, 1, "R.", 2),
            MessageSaver.ExplainOriginalFailure(3, 3, "R.", 0),
            MessageSaver.Describe(1, ["C:/x/a.eml"], "C:/x", 0, null).Text!,
            MessageSaver.Describe(3, ["a", "b", "c"], "C:/x", 0, null).Text!,
            MessageSaver.Describe(1, [], "C:/x", 1, "the message is not available offline").Text!,
            MessageSaver.Describe(2, [], "C:/x", 2, null).Text!,
            MessageSaver.Describe(3, ["a", "b"], "C:/x", 1, "Disk full").Text!,
            MessageSaver.Describe(3, ["a"], "C:/x", 2, "Disk full").Text!,
            MessageSaver.PrintTitle(""),
            MessageSaver.PrintTitle(SubjectText.NoSubjectStored),
            MessageSaveUi.AlreadySavedText(1, 3, "Mail"),
            string.Join("|", MessageSaveFormats.All.Select(MessageSaveFormats.DisplayName)),
            StringsHelper.Count(1, Strings.MessageSaveUi_SaveManyTitle_One, Strings.MessageSaveUi_SaveManyTitle_Other),
            StringsHelper.Count(4, Strings.MessageSaveUi_SaveManyTitle_One, Strings.MessageSaveUi_SaveManyTitle_Other),
        });
        Assert.Equal(
        [
            "s1; s2; s3; s4; s5; s6; s7; s8; s9; s10; and 2 more",
            "s1; s2; s3; s4; s5; s6; s7; s8; s9; s10; and 3 more",
            "Read, flagged (Follow up), replied, forwarded",
            "Unread, flagged",
            "No subject.eml",
            "The original of this message could not be saved. R.\n\nYou can save it as a text file, web page, or PDF instead. Choose another format?",
            "The originals of 1 of 3 messages could not be saved; the other 2 were. R.\n\nYou can save it as a text file, web page, or PDF instead. Choose another format?",
            "The originals of 3 of 3 messages could not be saved. R.\n\nYou can save them as a text file, web page, or PDF instead. Choose another format?",
            "Saved a.eml in x.",
            "Saved 3 messages in x.",
            "Could not save the message: the message is not available offline.",
            "Could not save the 2 messages: an unknown error.",
            "Saved 2 of 3 messages in x. 1 could not be saved: Disk full.",
            "Saved 1 of 3 messages in x. 2 could not be saved: Disk full.",
            "Message",
            "(no subject)",
            "1 of these 3 messages are already saved in Mail.\n\nReplace the saved copies?\n\nYes replaces them. No keeps both, saving new copies beside them. Cancel saves nothing.",
            "Email message|Text file|Web page|PDF",
            "Save 1 Messages",
            "Save 4 Messages",
        ], texts);
    }

    [Fact]
    public void ASavedMessageKeepsItsEnglishLabelsAndIsMarkedAsEnglish()
    {
        var (rows, text, html) = English(() =>
        {
            var one = Detail("", new AttachmentModel { FileName = "a.pdf", FileSize = 2048 });
            var two = Detail(SubjectText.NoSubjectStored, new AttachmentModel { FileName = "", FileSize = 10 }, new AttachmentModel { FileName = "b", FileSize = 3 * 1_048_576 });
            return (MessageExport.BuildDetails(one, Context).Concat(MessageExport.BuildDetails(two, Context)).ToList(),
                    MessageExport.BuildTextDocument(one, Context),
                    MessageExport.BuildHtmlDocument(two, Context));
        });
        var labels = rows.Select(r => r.Label).Distinct().ToList();
        Assert.Equal(["Subject", "From", "To", "Date", "Account", "Folder", "Status", "Attachment", "Saved", "Attachments (2)"], labels);
        Assert.Equal("(no subject)", rows[0].Value);
        Assert.Equal("Unread, replied", rows.First(r => r.Label == "Status").Value);
        Assert.Equal("a.pdf (2 KB)", rows.First(r => r.Label == "Attachment").Value);
        Assert.Equal("unnamed attachment (10 B), b (3.0 MB)", rows.First(r => r.Label == "Attachments (2)").Value);
        Assert.EndsWith(", from QuickMail", rows.First(r => r.Label == "Saved").Value);
        Assert.Contains("[This message has no plain-text version. This is text extracted from its formatted version.]", text);
        Assert.StartsWith("<!DOCTYPE html><html lang=\"en\">", html);
        Assert.Contains("<title>(no subject)</title>", html);
        Assert.Contains(">Message details</caption>", html);
        // The subject is the heading, not a row of the table.
        Assert.DoesNotContain("<th scope=\"row\">Subject</th>", html);
        Assert.Contains("<th scope=\"row\">Attachments (2)</th>", html);
    }

    [Fact]
    public void ASavedPageIsMarkedWithTheLanguageItsLabelsAreIn() =>
        Assert.Equal("nl", InCultures("nl-NL", "nl-NL", () => MessageExport.ShownLanguage));

    [Theory]
    [InlineData("en-US", "en")]
    [InlineData("nl-NL", "nl")]
    public void ASavedPagesOwnWordsFollowTheUiLanguageAndTheBodyStaysEnglish(string culture, string lang)
    {
        // A formatted message, and a plain-text one (which goes through the page's other branch).
        var (html, plain) = InCultures(culture, culture, () => (
            MessageExport.BuildHtmlDocument(Detail("Lunch"), Context),
            MessageExport.BuildHtmlDocument(new MailMessageDetail { Subject = "Lunch", PlainTextBody = "Hi", HtmlBody = "" }, Context)));
        foreach (var page in new[] { html, plain })
        {
            // The page's own words (title, details, caption) are in the UI language...
            Assert.StartsWith($"<!DOCTYPE html><html lang=\"{lang}\">", page);
            // ...and the sender's body is marked as the reading pane marks it, whatever QuickMail is in.
            Assert.Contains("<hr><main lang=\"en\">", page);
            Assert.Single(Regex.Matches(page, "<main\\b"));
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData(SubjectText.NoSubjectStored)]
    public void AMessageWithNoSubjectIsSavedUnderTheNoSubjectName(string subject)
    {
        var message = new MailMessageSummary
        {
            Subject = subject, From = "Ann <a@example.com>",
            Date = new DateTimeOffset(2026, 9, 17, 14, 32, 0, TimeSpan.Zero),
        };
        var english = English(() => MessageExport.BuildFileName(message, MessageSaveFormat.Eml));
        Assert.StartsWith("No subject - Ann - ", english, StringComparison.Ordinal);
        Assert.DoesNotContain("(no subject)", english, StringComparison.Ordinal);
        // A file name written to disk is never localized: the same English under Dutch and the
        // pseudo-language (#1313).
        Assert.Equal(english, InCultures("nl-NL", "en-US", () => MessageExport.BuildFileName(message, MessageSaveFormat.Eml)));
        Assert.Equal(english, Pseudo(() => MessageExport.BuildFileName(message, MessageSaveFormat.Eml)));
    }

    [Fact]
    public void ARowForAMessageWithNoSubjectIsAllOneLanguage()
    {
        // The subject a backend stores for a message with none is shown and spoken through
        // SubjectDisplay, so under the pseudo-language no English is left in the row's name.
        var message = new MailMessageSummary { Subject = SubjectText.NoSubjectStored, From = "Ann", IsRead = false };
        var conversation = new ConversationGroup { NormalizedSubject = "", Messages = [message] };
        var sender = new SenderGroup { SenderKey = "Ann", Messages = [message] };

        var (row, group, senderRow, shown) = Pseudo(() => (
            RowSpeechBuilder.Build(RowKind.Message, RowFieldCatalog.ValuesFor(RowKind.Message, message),
                [On("from"), On("subject")], showLabels: true),
            RowSpeechBuilder.Build(RowKind.Conversation, RowFieldCatalog.ValuesFor(RowKind.Conversation, conversation),
                [On("subject")], showLabels: true),
            RowSpeechBuilder.Build(RowKind.SenderGroup, RowFieldCatalog.ValuesFor(RowKind.SenderGroup, sender),
                [On("newestsubject")], showLabels: true),
            message.SubjectDisplay));
        var noSubject = Pseudo(() => Strings.MainVm_NoSubject);
        foreach (var text in new[] { row, group, senderRow, shown })
        {
            Assert.Contains(noSubject, text, StringComparison.Ordinal);
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text.Replace("Ann", "", StringComparison.Ordinal)), text);
        }
        // Sorting, searching and grouping still see what was stored.
        Assert.Equal(SubjectText.NoSubjectStored, message.Subject);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "   ")]
    [InlineData(SubjectText.NoSubjectStored, "(no subject)")]
    [InlineData("Lunch", "Lunch")]
    public void OnlyTheStoredStandInIsWordedABlankSubjectStaysBlank(string subject, string shown)
    {
        // What English users see is unchanged: a blank subject was blank before, and still is, so the
        // sender group's empty-subject line still collapses.
        var message = new MailMessageSummary { Subject = subject };
        var conversation = new ConversationGroup { NormalizedSubject = "", Messages = [message] };
        var sender = new SenderGroup { SenderKey = "Ann", Messages = [message] };
        var texts = English(() => (message.SubjectDisplay, conversation.SubjectDisplay, sender.NewestSubjectDisplay));
        Assert.Equal((shown, shown, shown), texts);
    }

    [Fact]
    public void SubjectDisplayChangesWhenTheSubjectDoes()
    {
        var message = new MailMessageSummary { Subject = "Old" };
        var raised = new List<string?>();
        message.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        message.Subject = "New";
        Assert.Contains(nameof(MailMessageSummary.SubjectDisplay), raised);
        Assert.Equal("New", message.SubjectDisplay);
        // Display only: never written out with the message.
        Assert.NotNull(typeof(MailMessageSummary).GetProperty(nameof(MailMessageSummary.SubjectDisplay))!
            .GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute), false).SingleOrDefault());
    }

    [Fact]
    public void RowSpeechAndItsWordsKeepTheirEnglish()
    {
        var texts = English(() => new[]
        {
            RowSpeech(RowKind.Conversation, Conversation(1, 0, 1), On("count")),
            RowSpeech(RowKind.Conversation, Conversation(3, 2, 3), On("count"), On("hasunread"), On("unreadcount"), On("unreadoftotal")),
            RowSpeech(RowKind.Conversation, Conversation(3, 2, 3), On("count", "mails"), On("unreadcount", "new"), On("unreadoftotal", "")),
            RowSpeech(RowKind.Message, ["", "read", true, "Ann", "", "", "", false, false, false, "", "", true, true],
                On("status"), On("attachments"), On("unread", mode: SpeakMode.Always), On("replied", mode: SpeakMode.Always),
                On("forwarded", mode: SpeakMode.Always), On("mailinglist"), On("watched")),
            RowSpeechBuilder.Build(RowKind.Message, ["Follow up", "", false, "Ann", "Hi", "", "", false, false, false, "", "Work", false, false],
                [On("flag"), On("from"), On("subject"), On("folder")], showLabels: true),
            string.Join("|", Enum.GetValues<RowKind>().SelectMany(RowFieldCatalog.For).Select(RowFieldWords.DefaultWord).Distinct()),
        });
        Assert.Equal(
        [
            "1 message.",
            "3 messages. Has unread. 2 unread. 2 of 3 unread.",
            "3 mails. 2 new. 2 of 3.",
            "read. attachments. read. not replied. not forwarded. mailing list. watched.",
            "Flag: Follow up. From: Ann. Subject: Hi. Folder: Work.",
            "Flag|Status|attachments|From|Subject|Preview|Date|unread|replied|forwarded|To|Folder|mailing list|watched|messages|Has unread|Newest subject",
        ], texts);
    }

    [Fact]
    public void ModelsKeepTheirEnglish()
    {
        AccountModel Account(bool connected, int unread, bool shared)
        {
            var a = new AccountModel { AccountName = "Work", IsShared = shared };
            a.IsConnected = connected;
            a.TotalUnread = unread;
            return a;
        }
        FolderTreeNode Node(int unread, SpecialFolderKind kind = SpecialFolderKind.None) =>
            new() { Label = "Box", Folder = new MailFolderModel { DisplayName = "Box", UnreadCount = unread, Kind = kind } };

        var texts = English(() => new[]
        {
            new MailMessageSummary { IsRead = false, From = "Ann", Subject = "Hi" }.ToString(),
            new MailMessageSummary { IsRead = true }.ToString(),
            new MailMessageSummary { IsReplied = true }.StatusDisplay,
            new MailMessageSummary { IsRead = true, IsForwarded = true }.StatusDisplay,
            new MailMessageSummary { IsRead = false }.StatusDisplay,
            new MailMessageSummary { IsRead = true }.ReadStatusLabel,
            new MailFolderModel { DisplayName = "Box", UnreadCount = 1 }.AutomationName,
            Node(1).AutomationName, Node(1234).ItemStatusLabel,
            Node(2, SpecialFolderKind.Outbox).AutomationName, Node(1, SpecialFolderKind.Outbox).ItemStatusLabel,
            new FolderTreeNode { Label = "Cal", IsDefaultCalendar = true }.AutomationName,
            new FolderTreeNode { Label = "Cal", IsDefaultCalendar = true }.DefaultCalendarDisplay,
            new FolderTreeNode { Label = "Team", IsSharedAccount = true }.AutomationName,
            Account(false, 0, false).StatusLabel, Account(true, 0, false).StatusLabel, Account(true, 1630, false).StatusLabel,
            Account(false, 0, true).AccessibleName, Account(true, 0, false).AccessibleName,
            Account(true, 1630, false).AccessibleName, Account(true, 1, true).AccessibleName,
            new AttachmentModel().AccessibleName, new AttachmentModel { FileName = "a", FileSize = 1536 }.AccessibleName,
            new OutboxItem { Kind = OutboxKind.Send, State = OutboxState.Pending }.StateDisplay,
            new OutboxItem { Kind = OutboxKind.Draft, State = OutboxState.Sending }.StateDisplay,
            new OutboxItem { State = OutboxState.Failed, LastError = "Boom" }.StateDisplay,
            new OutboxItem { State = OutboxState.Pending, LastError = OutboxItem.AwaitingSignInReason }.StateDisplay,
            new OutboxItem { Kind = OutboxKind.Send, State = OutboxState.Sending, Subject = "Hi" }.ToString(),
            new ConversationGroup().ToString(), new SenderGroup().ToString(),
            MessageTabViewModel.TruncateTitle(""), MessageTabViewModel.TruncateTitle(SubjectText.NoSubjectStored),
            MessageTabViewModel.TooltipFor(""),
            new MessageListTabViewModel().Title, new MessageListTabViewModel().Model.Tooltip,
            StartupFolderMigration.ShownLabel("AllWatched", "", "Watched Conversations"),
            StartupFolderMigration.ShownLabel("AllInboxes", "", ""),
            StartupFolderMigration.ShownLabel("Projects", Guid.NewGuid().ToString(), "Projects"),
            StartupFolderMigration.ShownLabel("view:1", "", ""),
            StringsHelper.Count(3, Strings.Toast_NewMessages_One, Strings.Toast_NewMessages_Other),
            StringsHelper.Format(Strings.Toast_Watched, "Plans"),
            StringsHelper.Count(2, Strings.Toast_NewWatched_One, Strings.Toast_NewWatched_Other),
        });
        Assert.Equal(
        [
            "unread. Ann. Hi", "Message", "Replied", "Fwd", "New", "read",
            "Box, 1 unread", "Box, 1 unread", "1234 unread", "Box, 2 waiting", "1 waiting",
            "Cal, default calendar", "(default)", "Team, shared mailbox",
            "Disconnected", "Connected", "Connected — 1,630 unread",
            "Work, shared mailbox, disconnected", "Work, connected", "Work, connected, 1630 unread", "Work, shared mailbox, connected, 1 unread",
            "(unnamed attachment)", "a, 2 KB",
            "Waiting to send", "Uploading draft…", "Failed: Boom", "Waiting for its account to be signed in", "Sending…: Hi",
            "Conversation", "Group",
            "Untitled", "(no subject)", "",
            "Messages", "Message list",
            "Watched Conversations", "All Inboxes", "Projects", "view:1",
            "3 new messages", "Watched: Plans", "2 new in watched conversations",
        ], texts);
    }

    [Fact]
    public void TheTextIsReadInTheUiLanguage()
    {
        // Values with no letters, so any letter left outside the ⟦ ⟧ marks is English typed into code.
        var texts = Pseudo(() =>
        {
            var detail = Detail("", new AttachmentModel { FileName = "1", FileSize = 5 }, new AttachmentModel { FileName = "", FileSize = 5_000_000 });
            var context = new MessageSaveContext("1", "2", "3", DateTimeOffset.Now);
            var list = new List<string>();
            list.AddRange(MessageExport.BuildDetails(detail, context).Select(r => r.Label));
            list.Add(MessageExport.StatusText(new MailMessageSummary { IsRead = true, FlagId = "f", IsReplied = true, IsForwarded = true }, "7"));
            // Not the file name: names written to disk stay English (AMessageWithNoSubjectIsSavedUnderTheNoSubjectName).
            list.Add(MessageSaver.ExplainOriginalFailure(3, 1, "", 2));
            list.Add(MessageSaver.ExplainOriginalFailure(1, 1, "", 0));
            list.Add(MessageSaver.Describe(3, ["1", "2"], "C:/5", 1, null).Text!);
            list.Add(MessageSaver.Describe(2, [], "C:/5", 2, null).Text!);
            list.Add(MessageSaver.Describe(1, ["C:/5/1"], "C:/5", 0, null).Text!);
            list.Add(MessageSaver.PrintTitle(""));
            list.Add(MessageSaveUi.AlreadySavedText(1, 2, "5"));
            list.AddRange(MessageSaveFormats.All.Select(MessageSaveFormats.DisplayName));
            list.Add(SenderList.Describe(Enumerable.Range(1, 11).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList()));
            foreach (var kind in Enum.GetValues<RowKind>())
                foreach (var def in RowFieldCatalog.For(kind))
                {
                    list.Add(def.DisplayName);
                    list.Add(def.SpokenLabel);
                    list.Add(RowFieldWords.DefaultWord(def));
                    if (def.FalseWord is { } f) list.Add(f);
                }
            list.Add(RowSpeech(RowKind.Conversation, Conversation(3, 2, 3), On("count"), On("unreadcount"), On("unreadoftotal")));
            list.Add(RowSpeech(RowKind.Conversation, Conversation(1, 1, 1), On("count"), On("unreadcount"), On("unreadoftotal")));
            list.Add(new MailMessageSummary { IsReplied = true }.StatusDisplay);
            list.Add(new MailMessageSummary { IsRead = false }.ReadStatusLabel);
            list.Add(new MailMessageSummary().ToString());
            list.Add(new FolderTreeNode { Label = "1", Folder = new MailFolderModel { UnreadCount = 2 } }.AutomationName);
            list.Add(new FolderTreeNode { Label = "1", Folder = new MailFolderModel { UnreadCount = 2, Kind = SpecialFolderKind.Outbox } }.ItemStatusLabel);
            list.Add(new FolderTreeNode { Label = "1", IsDefaultCalendar = true }.AutomationName);
            list.Add(new FolderTreeNode { Label = "1", IsDefaultCalendar = true }.DefaultCalendarDisplay);
            var account = new AccountModel { AccountName = "1", IsShared = true };
            account.IsConnected = true;
            account.TotalUnread = 4;
            list.Add(account.AccessibleName);
            list.Add(account.StatusLabel);
            list.Add(new AttachmentModel().AccessibleName);
            list.Add(new AttachmentModel { FileName = "1", FileSize = 2_000_000 }.FileSizeDisplay);
            list.Add(new OutboxItem { State = OutboxState.Pending, LastError = OutboxItem.AwaitingSignInReason }.StateDisplay);
            list.Add(new OutboxItem { Kind = OutboxKind.Draft }.StateDisplay);
            // Stored in English and worded when shown, like the sign-in reason above (#1503).
            list.Add(new OutboxItem { Kind = OutboxKind.Send, State = OutboxState.Pending, LastError = CertificateRevocation.StoredReason }.StateDisplay);
            list.Add(new OutboxItem { Kind = OutboxKind.Draft, State = OutboxState.Pending, LastError = CertificateRevocation.StoredReason }.StateDisplay);
            list.Add(new ConversationGroup().ToString());
            list.Add(MessageTabViewModel.TruncateTitle(SubjectText.NoSubjectStored));
            list.Add(new MessageListTabViewModel().Title);
            list.Add(StartupFolderMigration.ShownLabel("AllMail", "", "All Mail"));
            list.Add(StringsHelper.Format(Strings.Toast_Watched, "1"));
            return list;
        });
        foreach (var text in texts)
            Assert.False(UiLanguage.HasEnglishOutsideStrings(text), text);
    }

    [Fact]
    public void ThePageAMessageIsSavedAsHasNoEnglishOutsideTheStrings()
    {
        var html = Pseudo(() => MessageExport.BuildHtmlDocument(
            new MailMessageDetail { Subject = "", PlainTextBody = "", HtmlBody = "" }, new MessageSaveContext("1", "2", null, DateTimeOffset.Now)));
        var caption = Regex.Match(html, "<caption[^>]*>(.*?)</caption>").Groups[1].Value;
        var title = Regex.Match(html, "<title>(.*?)</title>").Groups[1].Value;
        Assert.False(UiLanguage.HasEnglishOutsideStrings(System.Net.WebUtility.HtmlDecode(caption)), caption);
        Assert.False(UiLanguage.HasEnglishOutsideStrings(System.Net.WebUtility.HtmlDecode(title)), title);
    }

    // The files this conversion owns, the literals each may still hold (ids, protocol strings,
    // file patterns), and how many Strings uses each must have, so the scan is seen to read them.
    public static TheoryData<string, int, string[]> OwnedFiles => new()
    {
        { "Helpers/SenderList.cs", 2, ["; "] },
        { "Helpers/MessageExport.cs", 29, [   // the saved page's style sheet, and the no-subject file name, which stays English
            "main table{max-width:100%;border-collapse:collapse;}main td,main th{vertical-align:top;}",
            "main img{max-width:100%;height:auto;}", "No subject"] },
        { "Helpers/RowSpeechBuilder.cs", 8, [] },
        { "Helpers/SubjectText.cs", 1, ["(no subject)"] },
        { "ViewModels/MessageSaver.cs", 25, [] },
        { "Views/MessageSaveUi.cs", 15, ["*.html;*.htm", "Page.printToPDF", "data", "QuickMail", "WebView2"] },
        { "Models/MessageSaveFormat.cs", 4, [] },
        { "Models/AttachmentModel.cs", 4, [] },
        { "Models/RowFieldCatalog.cs", 60, ["From", "Subject", "Preview", "Count", "To"] },
        { "Models/RowFieldWords.cs", 3, [] },
        { "Models/MailMessageSummary.cs", 8, [] },
        { "Models/MailFolderModel.cs", 2, [] },
        { "Models/FolderTreeNode.cs", 11, [] },
        { "Models/AccountModel.cs", 14, [] },
        { "Models/OutboxItem.cs", 10, ["outbox-", "Waiting for its account to be signed in"] },
        { "Models/ConversationGroup.cs", 1, [] },
        { "Models/SenderGroup.cs", 1, [] },
        { "Services/StartupFolderMigration.cs", 8, ["IsDefault", "Name", "VirtualFolderKey", "Folders", "FolderFullName", "AccountId", "FolderDisplayName", "Id", "views.json", "view:",
            "AllMail", "AllInboxes", "AllDrafts", "AllSent", "AllArchive", "AllTrash", "AllFlagged", "AllWatched",
            "leaving the file untouched rather than overwriting it."] },
        { "Services/WindowsToastNotificationService.cs", 4, ["newmail", "watchedmail", "action", "openMail", "accountId", "folder", "messageId", "info"] },
        { "ViewModels/MessageTabViewModel.cs", 1, [] },
        { "ViewModels/MessageListTabViewModel.cs", 2, [] },
    };

    private static readonly Regex Literal = new(@"\$?@?""((?:[^""\\]|\\.)*)""");

    // Text a person reads: two or more words ("Waiting to send", "of these {1} messages"), or one
    // capitalized word ("Failed", "Messages"). Ids, binding paths, MIME types, extensions and JSON
    // are single tokens and pass; a capitalized one (a binding path such as "Subject") is allowed
    // by name per file.
    private static bool LooksLikeWords(string text)
    {
        var words = Regex.Replace(text, @"\{[^{}]*\}", " ");
        return Regex.IsMatch(words, @"(?:^|[\s(])[A-Za-z][a-z']+[,.:;!?…]?\s+[a-z][a-z']+\b")
            || Regex.IsMatch(words.Trim(), @"^[A-Z][a-z]+[.…!?:]?$");
    }
    private static readonly Regex StringsUse = new(@"\b(?:Strings|S)\.[A-Z]\w+_\w+");

    [Theory]
    [MemberData(nameof(OwnedFiles))]
    public void TheSharedCodeTypesNoEnglishIntoWhatPeopleSeeOrHear(string file, int minimumStrings, string[] allowed)
    {
        var source = File.ReadAllText(Path.Combine(ImapAttachmentFlagRuleTests.RepoRoot(), "QuickMail", file));
        var found = new List<string>();
        foreach (var raw in source.Split('\n'))
        {
            var line = raw.Trim();
            // Comments, and what only the log or a developer reads.
            if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('*')
                || line.Contains("LogService.", StringComparison.Ordinal) || line.Contains("Debug.", StringComparison.Ordinal))
                continue;
            var code = Regex.Replace(line, @"\s//.*$", "");
            foreach (Match m in Literal.Matches(code))
            {
                var text = m.Groups[1].Value;
                if (LooksLikeWords(text) && !allowed.Contains(text)) found.Add(text);
            }
        }
        Assert.True(found.Count == 0, $"English typed into {file}: " + string.Join(" | ", found));
        var uses = StringsUse.Count(source);
        Assert.True(uses >= minimumStrings,
            $"{file} has {uses} uses of Strings; expected at least {minimumStrings}, so the scan may not be reading it.");
    }
}
