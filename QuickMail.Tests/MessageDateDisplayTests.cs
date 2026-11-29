using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Xml.Linq;
using QuickMail.Models;
using Xunit;

namespace QuickMail.Tests;

/// <summary>
/// The reading pane and message window headers show a message's date in the machine's local zone,
/// as the message list does (#1129). They used to bind <c>MessageDetail.Date</c> with
/// <c>StringFormat='{}{0:f}'</c>, which formats a <see cref="DateTimeOffset"/> in its own offset:
/// a message dated in UTC read "8:04 PM" in the header and "2:04P" in the list on a Central-time
/// machine.
///
/// <para>Every expectation is computed with <see cref="DateTimeOffset.ToLocalTime"/>, so these pass
/// in whatever zone the CI runner is in. On a UTC runner the old binding would also have passed the
/// model tests; the XAML tests are what catch a header going back to binding <c>Date</c> directly,
/// because they use a date whose offset is not the machine's.</para>
/// </summary>
public class MessageDateDisplayTests
{
    private static readonly DateTimeOffset UtcDate = new(2026, 11, 28, 20, 4, 0, TimeSpan.Zero);

    private static string Local(DateTimeOffset d) =>
        d.ToLocalTime().ToString("f", CultureInfo.CurrentCulture);

    /// <summary>An offset guaranteed to differ from the machine's own at <paramref name="instant"/>.</summary>
    private static TimeSpan ForeignOffset(DateTimeOffset instant)
    {
        var local = TimeZoneInfo.Local.GetUtcOffset(instant);
        return local == TimeSpan.FromHours(9) ? TimeSpan.FromHours(-5) : TimeSpan.FromHours(9);
    }

    [Fact]
    public void DateFullDisplay_UtcDate_ShowsLocalTime()
    {
        var message = new MailMessageSummary { Date = UtcDate };

        Assert.Equal(Local(UtcDate), message.DateFullDisplay);
    }

    [Fact]
    public void DateFullDisplay_ForeignOffset_ShowsTheSameInstantInLocalTime()
    {
        var foreign = UtcDate.ToOffset(ForeignOffset(UtcDate));
        var message = new MailMessageSummary { Date = foreign };

        Assert.Equal(Local(UtcDate), message.DateFullDisplay);
        // The bug itself: formatting the offset's own clock time gives a different string.
        Assert.NotEqual(foreign.ToString("f", CultureInfo.CurrentCulture), message.DateFullDisplay);
    }

    [Fact]
    public void DateFullDisplay_AgreesWithTheMessageListDay()
    {
        // The list (DateDisplay) shows "M/d/yyyy" for a day other than today. The header must name
        // the same day, which a UTC header does not near midnight. Both strings are read back and
        // compared, so the two displays drifting apart fails here. A date long past, so it is
        // never "today" whenever the test runs.
        var nearMidnightUtc = new DateTimeOffset(2020, 3, 15, 2, 30, 0, TimeSpan.Zero);
        var message = new MailMessageSummary { Date = nearMidnightUtc };

        var listDay = DateTime.ParseExact(message.DateDisplay, "M/d/yyyy", CultureInfo.CurrentCulture);
        var headerDay = DateTime.ParseExact(message.DateFullDisplay, "f", CultureInfo.CurrentCulture).Date;
        Assert.Equal(listDay, headerDay);
    }

    [Fact]
    public void DateFullDisplay_AgreesWithTheMessageListTime_ForToday()
    {
        // For today the list shows "h:mm" plus A or P; the header must show the same clock time.
        var now = DateTimeOffset.UtcNow;
        var today = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, TimeSpan.Zero);
        var message = new MailMessageSummary { Date = today };
        var list = message.DateDisplay;
        Assert.SkipWhen(list.Contains('/'), "The local day turned over while the test ran.");

        var header = DateTime.ParseExact(message.DateFullDisplay, "f", CultureInfo.CurrentCulture);
        var listTime = DateTime.ParseExact(list[..^1], "h:mm", CultureInfo.CurrentCulture);
        var listHour = listTime.Hour % 12 + (list[^1] == 'P' ? 12 : 0);
        Assert.Equal((listHour, listTime.Minute), (header.Hour, header.Minute));
    }

    [Fact]
    public void DateFullDisplay_NoDate_IsEmpty()
    {
        Assert.Equal(string.Empty, new MailMessageSummary().DateFullDisplay);
    }

    [Fact]
    public void SettingDate_RaisesPropertyChangedForDateFullDisplay()
    {
        var message = new MailMessageDetail();
        var raised = false;
        ((INotifyPropertyChanged)message).PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MailMessageSummary.DateFullDisplay)) raised = true;
        };

        message.Date = UtcDate;

        Assert.True(raised);
    }

    /// <summary>Holds a detail the way MainViewModel and MessageWindowViewModel do.</summary>
    public sealed class DetailHost
    {
        public MailMessageDetail? MessageDetail { get; init; }
    }

    /// <summary>
    /// Evaluates the header's real binding, as written in the window's XAML, against a message whose
    /// offset is not the machine's, and checks the text a reader sees is the local time.
    /// </summary>
    [StaTheory]
    [InlineData("MainWindow.xaml")]
    [InlineData("MessageWindow.xaml")]
    public void DateField_Binding_ShowsLocalTime(string file)
    {
        var textBinding = DateFieldTextAttribute(file);
        var foreign = UtcDate.ToOffset(ForeignOffset(UtcDate));

        var box = BuildTextBox(textBinding,
            new DetailHost { MessageDetail = new MailMessageDetail { Date = foreign } });

        Assert.Equal(Local(UtcDate), box.Text);
    }

    [StaTheory]
    [InlineData("MainWindow.xaml")]
    [InlineData("MessageWindow.xaml")]
    public void DateField_Binding_NoMessage_IsEmpty(string file)
    {
        // A message first, so the binding is proven live before it is taken away; otherwise an
        // unevaluated binding would pass on its fallback alone.
        var box = BuildTextBox(DateFieldTextAttribute(file),
            new DetailHost { MessageDetail = new MailMessageDetail { Date = UtcDate } });
        Assert.NotEqual(string.Empty, box.Text);

        box.DataContext = new DetailHost();
        Settle(box);

        Assert.Equal(string.Empty, box.Text);
    }

    /// <summary>
    /// A binding on an element outside any visual tree attaches to its data context in a queued
    /// binding-engine task, not when DataContext is set; run the queue so it has.
    /// </summary>
    private static void Settle(TextBox box)
    {
        box.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
        BindingOperations.GetBindingExpression(box, TextBox.TextProperty)?.UpdateTarget();
    }

    /// <summary>
    /// A TextBox carrying the binding exactly as the XAML declares it (path, StringFormat,
    /// converter, fallback), bound with <paramref name="dataContext"/> already in place.
    /// </summary>
    private static TextBox BuildTextBox(string textBinding, object dataContext)
    {
        XNamespace wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        var markup = new XElement(wpf + "TextBox", new XAttribute("Text", textBinding)).ToString();
        var parsed = XamlReader.Parse(markup) as TextBox;
        Assert.NotNull(parsed);
        var binding = BindingOperations.GetBindingBase(parsed, TextBox.TextProperty);
        Assert.NotNull(binding);

        var box = new TextBox { DataContext = dataContext };
        box.SetBinding(TextBox.TextProperty, binding);
        Settle(box);
        return box;
    }

    private static string DateFieldTextAttribute(string file)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var root = XDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "QuickMail", "Views", file))).Root!;
        var field = root.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == "TextBox" && (string?)e.Attribute(x + "Name") == "DateField");
        Assert.NotNull(field);
        var text = (string?)field.Attribute("Text");
        Assert.False(string.IsNullOrEmpty(text), $"DateField in {file} has no Text binding.");
        return text!;
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "QuickMail", "Views")))
                return dir.FullName;
        throw new InvalidOperationException("Repo source tree not found from " + AppContext.BaseDirectory + ".");
    }
}
