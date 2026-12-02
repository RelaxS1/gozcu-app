using System.Text.Json;
using Gozcu.Core;
using Xunit;

namespace Gozcu.Core.Tests;

/// <summary>Kart yeri (Mac'teki GozcuTests ile aynı beklentiler).</summary>
public class CardPlacementTests
{
    [Fact] public void DefaultIsTopRightCorner()
    {
        var o = CardPlacement.Standard.Origin(300, 200, 1920, 1050);
        Assert.Equal((1920 - 300 - 12d, 12d), o);
        Assert.Equal(o, CardPlacement.Standard.Origin(300, 600, 1920, 1050));
    }

    [Fact] public void BottomCornerGrowsUpward()
    {
        var p = new CardPlacement(CardCorner.BottomRight, 12, 12, null);
        var small = p.Origin(300, 200, 1920, 1050);
        var tall = p.Origin(300, 500, 1920, 1050);
        Assert.Equal(1050 - 12, small.Y + 200);
        Assert.Equal(1050 - 12, tall.Y + 500);
    }

    [Fact] public void NeverLeavesTheScreen()
    {
        Assert.Equal(0, CardPlacement.Standard.Origin(300, 2000, 1920, 1050).Y);
        var lost = new CardPlacement(CardCorner.TopLeft, 3000, 3000, null).Origin(300, 200, 1366, 728);
        Assert.Equal((1366 - 300d, 728 - 200d), lost);
    }

    [Fact] public void DropSnapsNearCornerElseStays()
    {
        Assert.Equal(new CardPlacement(CardCorner.BottomRight, 12, 12, "B"), CardPlacement.Dropped(1600, 900, 20, 30, "B"));
        Assert.Equal(new CardPlacement(CardCorner.TopLeft, 300, 211, null), CardPlacement.Dropped(300.4, 210.6, 1300, 600, null));
        Assert.Equal(12, CardPlacement.Dropped(-40, 500, 1700, 300, null).Dx);
    }

    [Fact] public void SurvivesSettingsFile()
    {
        var p = new CardPlacement(CardCorner.BottomLeft, 40, 90, @"\\.\DISPLAY2");
        Assert.Equal(p, JsonSerializer.Deserialize<CardPlacement>(JsonSerializer.Serialize(p)));
    }
}
