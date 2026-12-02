using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

using TheIdeaPlace.Editor;

namespace QuickMail.Tests;

/// <summary>
/// Ordinary mail never meets the bound on what one read may take (ReadBudget in
/// <see cref="EditorHtml"/>). The bound is there for hostile mail, and
/// <see cref="EditorConverterDepartureTests"/> pins what it does to that. These tests are the
/// other half: every sample of the corpus the converters are proven equal on
/// (<see cref="EditorConverterEquivalenceTests"/>) is read with nothing refused, and is
/// charged at well under the rate the allowance grows at. A change that made ordinary mail
/// lose an address, a picture or its formatting fails here, by name.
/// </summary>
public class EditorReadBudgetTests
{
    /// <summary>
    /// The HTML of a sample of the equivalence corpus. The corpus is private to its tests,
    /// which are not to be changed for this, so it is read as it stands.
    /// </summary>
    private static string CorpusHtml(string sample)
    {
        var field = typeof(EditorConverterEquivalenceTests).GetField("HtmlByName", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("EditorConverterEquivalenceTests no longer has a field named HtmlByName: read its HTML corpus another way here.");
        var corpus = field.GetValue(null) as Dictionary<string, string>
            ?? throw new InvalidOperationException("EditorConverterEquivalenceTests.HtmlByName is no longer a dictionary of HTML by sample name.");
        return corpus[sample];
    }

    /// <summary>
    /// Nothing was refused, and the sample was charged no more than half of what the
    /// allowance grows by for HTML of its length. The 4,000,000 every read is allowed
    /// besides is left out of this on purpose: with it no sample this small could fail.
    /// </summary>
    private static void AssertReadAsOrdinaryMail(string sample, string html, EditorHtml.ReadCharge charge)
    {
        Assert.True(charge.Refused == 0,
            $"Sample \"{sample}\": {charge.Refused} pieces were refused by the read's budget. Ordinary mail must be read whole.");
        Assert.Equal(EditorHtml.AllowanceForAnyHtml + ((long)EditorHtml.AllowanceForEachCharacter * html.Length), charge.Allowance);
        Assert.True(2 * charge.Charged <= (long)EditorHtml.AllowanceForEachCharacter * html.Length,
            $"Sample \"{sample}\": {html.Length} characters of HTML were charged {charge.Charged}, " +
            $"{(html.Length == 0 ? 0 : (double)charge.Charged / html.Length):F1} times its length. " +
            $"The allowance grows by {EditorHtml.AllowanceForEachCharacter} times the length, and ordinary mail is to stay under half of that.");
    }

    [Theory]
    [MemberData(nameof(EditorConverterEquivalenceTests.HtmlSamples), MemberType = typeof(EditorConverterEquivalenceTests))]
    public void ReadingASampleOfTheCorpus_RefusesNothing_AndIsChargedUnderHalfTheRate(string sample)
    {
        var html = CorpusHtml(sample);

        EditorHtml.Read(html, out var charge);

        AssertReadAsOrdinaryMail(sample, html, charge);
    }

    /// <summary>
    /// The same for the HTML the editor writes for every body of the corpus, the bodies built
    /// by hand included: what the editor wrote is what it reads next, on a reply or a draft.
    /// </summary>
    [StaTheory]
    [MemberData(nameof(EditorConverterEquivalenceTests.ParagraphSamples), MemberType = typeof(EditorConverterEquivalenceTests))]
    public void ReadingWhatTheEditorWritesForASampleOfTheCorpus_RefusesNothing_AndIsChargedUnderHalfTheRate(string sample)
    {
        var html = EditorHtml.Write(EditorConverterEquivalenceTests.ParagraphSample(sample));

        EditorHtml.Read(html, out var charge);

        AssertReadAsOrdinaryMail(sample, html, charge);
    }

    /// <summary>
    /// The most a well-formed body can be charged for its length: every line one letter long,
    /// in all five formats. The letter is charged 58 (itself and the five elements around
    /// it) and the line break 17, from five characters of HTML: fifteen times. A megabyte of
    /// it is read whole, at under half the allowance.
    /// </summary>
    [Fact]
    public void AMegabyteOfOneLetterLinesInEveryFormat_IsChargedFifteenTimesItsLength_AndRefusedNothing()
    {
        const int Lines = 200_000;
        var html = "<p><b><i><u><s><code>" + new StringBuilder(5 * Lines).Insert(0, "a<br>", Lines) + "</code></s></u></i></b></p>";

        var read = EditorHtml.Read(html, out var charge);

        Assert.Equal(0, charge.Refused);
        Assert.Equal(75L * Lines, charge.Charged);
        Assert.True(charge.Charged <= 15L * html.Length, $"Charged {charge.Charged} for {html.Length} characters.");
        Assert.True(2 * charge.Charged < charge.Allowance, $"Charged {charge.Charged} of an allowance of {charge.Allowance}.");
        var run = Assert.Single(read).Runs[0];
        Assert.True(run is { Text: "a", Bold: true, Italic: true, Underline: true, Strike: true, Code: true });
    }
}
