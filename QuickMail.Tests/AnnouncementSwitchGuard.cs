using System;
using System.Reflection;
using QuickMail.Models;
using QuickMail.Views;
using Xunit.v3;

// Applied to the whole assembly, so every test is checked, including ones written after this.
[assembly: QuickMail.Tests.AnnouncementSwitchGuard]

namespace QuickMail.Tests;

/// <summary>
/// Fails any test that leaves one of AccessibilityHelper's announcement switches turned off.
///
/// <para><b>Why.</b> The switches are process-wide, and a real <c>ConfigService.Save</c> applies the
/// saved ones. A test that saves hints (or any category) turned off and doesn't put them back
/// silences every speech test that runs alongside or after it, and those fail at random with
/// "Heard: (nothing)". It happened twice from round-trip tests in different classes (#861, then the
/// <c>AnnounceHints</c> round trip in ConfigServiceSaveTests). This turns the race into a failure of
/// the test that caused it, every run.</para>
///
/// <para><b>How.</b> <see cref="AccessibilityHelper.ConfigureObserver"/> runs on the thread that called
/// <c>Configure</c>, so a thread-static records what the last call on this test's thread left. Only
/// that test is blamed; another test running in parallel is not. A test that turns a switch off on
/// purpose must restore it with <c>AccessibilityHelper.Configure(new ConfigModel())</c> in a
/// <c>finally</c>. The guard restores the defaults itself before failing, so one offender doesn't
/// fail the tests after it.</para>
/// </summary>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class AnnouncementSwitchGuardAttribute : BeforeAfterTestAttribute
{
    [ThreadStatic] private static bool _leftOff;

    static AnnouncementSwitchGuardAttribute() => Watch();

    /// <summary>Installs the observer. Idempotent; the static constructor calls it.</summary>
    internal static void Watch() => AccessibilityHelper.ConfigureObserver = allOn => _leftOff = !allOn;

    /// <summary>Whether the last Configure on this thread left a switch off.</summary>
    internal static bool LeftOffOnThisThread => _leftOff;

    public override void Before(MethodInfo methodUnderTest, IXunitTest test) => _leftOff = false;

    public override void After(MethodInfo methodUnderTest, IXunitTest test)
    {
        if (!_leftOff) return;
        _leftOff = false;
        AccessibilityHelper.Configure(new ConfigModel());

        throw new InvalidOperationException(
            $"{test.TestCase.TestClassName}.{methodUnderTest.Name} left an announcement switch turned off. " +
            "Saving a config through the real ConfigService applies its announcement switches to the whole " +
            "test process, which silences the speech tests running alongside. Restore them in a finally with " +
            "AccessibilityHelper.Configure(new ConfigModel()) (see AnnouncementSwitchGuard.cs).");
    }
}
