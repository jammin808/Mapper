using Avalonia.Headless.XUnit;
using PlayMap.App.ViewModels;
using PlayMap.Core.Model;

namespace PlayMap.App.Tests;

/// <summary>What an image sequence's card in the bin says: its pictures and their rate, that nobody has said it, or why the node did not
/// take the pictures as one sequence.</summary>
public sealed class SequenceCardTests
{
    private static async Task<MediaItemViewModel> Import(DeskHarness desk, string location, string name)
    {
        Assert.True((await desk.Session.SendAsync($"MEDIA IMPORT {location} {name}", Ct)).Ok);
        DeskHarness.Pump();
        await desk.Main.Play.RefreshAvailabilityAsync(Ct);
        DeskHarness.Pump();
        return desk.Main.Play.Media.Single(m => m.Name == name);
    }

    [AvaloniaFact]
    public async Task TheCardSaysThePicturesAndTheirRateOrThatNoneIsGiven()
    {
        await using var desk = new DeskHarness();
        DeskHarness.Pump();
        var card = await Import(desk, "/shows/titles/", "Titles");
        Assert.EndsWith("1920×1080 · png · 120 pictures · rate not given: plays at 25", card.Detail, StringComparison.Ordinal);
        Assert.Equal(("ready", "Here and playable"), (card.Availability, card.AvailabilityTip));
        Assert.True((await desk.Session.SendAsync($"MEDIA RATE {card.Id} 50", Ct)).Ok);
        DeskHarness.Pump();
        Assert.EndsWith("1920×1080 · png · 120 pictures · 50/1", card.Detail, StringComparison.Ordinal);
        var clip = desk.Main.Play.Media.First(m => desk.Link.CurrentProject.FindMedia(m.Id)!.Kind == MediaKind.Video);
        Assert.DoesNotContain("picture", clip.Detail, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ARefusedImportSaysWhyInPlaceOfADecoder()
    {
        await using var desk = new DeskHarness();
        DeskHarness.Pump();
        var card = await Import(desk, "/shows/refused/", "Two");
        const string why = "two sequences here: a_%05d.png (60) and b_%05d.png (60) — import one by its pattern";
        Assert.Equal(("unplayable", why, why), (card.Availability, card.AvailabilityTip, card.Detail));
        // A clip nothing here decodes keeps its own words.
        var clip = desk.Main.Play.Media.First(m => desk.Link.CurrentProject.FindMedia(m.Id)!.Kind == MediaKind.Video);
        clip.SetAvailability("unplayable", 0, "no decoder");
        Assert.Equal("Here, but this node cannot decode it", clip.AvailabilityTip);
    }
}
