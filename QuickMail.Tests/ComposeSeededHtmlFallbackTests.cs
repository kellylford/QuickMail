using QuickMail.Models;
using QuickMail.ViewModels;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// When the original message's HTML can't be loaded into the editor for a reply or forward, the
/// reply still opens, with the plain-text quote, instead of an error box over a half-built window.
/// </summary>
public class ComposeSeededHtmlFallbackTests
{
    private static ComposeViewModel SeededReply()
    {
        var vm = new ComposeViewModel(new StubSmtpService(), new StubAccountService(),
            new StubCredentialService(), new StubImapMailService(), new StubTemplateService());
        vm.Seed(new ComposeModel
        {
            Kind = ComposeKind.Reply,
            Body = "\n\nOn Monday, Sam wrote:\n> the original",
            HtmlBody = "<p>reply</p><blockquote><p>the original</p></blockquote>",
        });
        return vm;
    }

    [Fact]
    public void AFailedLoadOfTheOriginalFallsBackToThePlainQuote()
    {
        var vm = SeededReply();
        var loads = new List<string>();
        vm.LoadHtmlIntoEditorRequested += html =>
        {
            loads.Add(html);
            if (loads.Count == 1) throw new InvalidOperationException("editor refused the HTML");
        };

        Assert.True(vm.SetMode(ComposeMode.Html));

        Assert.Equal(2, loads.Count);
        Assert.Contains("blockquote", loads[0]);
        Assert.Contains("the original", loads[1]);
        Assert.NotEqual(loads[0], loads[1]);   // the plain-text body's HTML, not the original's again
    }

    [Fact]
    public void ALoadThatWorksIsNotRepeated()
    {
        var vm = SeededReply();
        var loads = new List<string>();
        vm.LoadHtmlIntoEditorRequested += loads.Add;

        Assert.True(vm.SetMode(ComposeMode.Html));

        Assert.Single(loads);
        Assert.Contains("blockquote", loads[0]);
    }
}
