using System.Threading;
using QuickMail.Models;
using QuickMail.Views;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// That <see cref="AnnouncementSwitchGuardAttribute"/> sees a switch left off on the test's own thread,
/// and not one set by another thread. These turn switches off for a moment, so they are in WpfTests
/// with the speech tests rather than alongside them, and each restores the defaults.
/// </summary>
[Collection("WpfTests")]
public class AnnouncementSwitchGuardTests
{
    [Fact]
    public void ASwitchLeftOffIsSeenAndRestoringClearsIt()
    {
        AnnouncementSwitchGuardAttribute.Watch();
        try
        {
            AccessibilityHelper.Configure(new ConfigModel { AnnounceHints = false });
            Assert.True(AnnouncementSwitchGuardAttribute.LeftOffOnThisThread);
        }
        finally
        {
            AccessibilityHelper.Configure(new ConfigModel());
        }

        Assert.False(AnnouncementSwitchGuardAttribute.LeftOffOnThisThread);
    }

    [Fact]
    public void ASwitchTurnedOffOnAnotherThreadIsNotBlamedOnThisTest()
    {
        AnnouncementSwitchGuardAttribute.Watch();
        var other = new Thread(() =>
        {
            try { AccessibilityHelper.Configure(new ConfigModel { CustomAnnouncements = false }); }
            finally { AccessibilityHelper.Configure(new ConfigModel()); }
        });
        other.Start();
        other.Join();

        Assert.False(AnnouncementSwitchGuardAttribute.LeftOffOnThisThread);
    }
}
