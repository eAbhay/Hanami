using Hanami.Core.Pets;
using Xunit;

namespace Hanami.Tests;

/// <summary>The extra animations (wave, stretches, carry, dash, flop, wall slide, pull-up …): played now and then by packs that have them, never missed by packs that don't.</summary>
public sealed class PetExtrasTests
{
    private static readonly PxRect Screen = new(0, 0, 1920, 1040);
    private static readonly int[] All = Enumerable.Range(1, ShimejiFrames.NumFrames).ToArray();

    private static List<PoseDef> One(int frame, int ticks = 25) => [new() { Frame = frame, Ticks = ticks, AnchorX = 128, AnchorY = 256 }];

    /// <summary>The map the published Hanami Shimeji packs carry, cut down to what matters here.</summary>
    private static PetMapping HanamiMap() => new()
    {
        ImagePixels = true,
        Animations = new()
        {
            ["grabWall"] = [new() { Frame = 13, Ticks = 250, AnchorX = 24, AnchorY = 256 }],
            ["climbWallUp"] = [.. new[] { 14, 12, 13 }.Select(f => new PoseDef { Frame = f, Ticks = 4, AnchorX = 24, AnchorY = 256, Vy = -1 })],
            ["jump"] = One(22),
            ["sitDangle"] = [.. new[] { 30, 31, 32, 31, 33 }.SelectMany(f => One(f, 5))],
            ["sleep"] = One(45), ["wave"] = One(29), ["fidget1"] = One(40), ["fidget2"] = One(41), ["fidget3"] = One(42), ["fidget4"] = One(46),
        },
    };

    private static PetBrain Pet(PetMapping? map, int seed = 1, string activity = "normal", IEnumerable<int>? frames = null, bool petdex = false)
    {
        var set = (frames ?? All).ToHashSet();
        var anims = PetAnimations.FromMapping(map, 256, 256);
        return new(new PetProfile(anims.CapabilitiesFor(set), set, 0.5, activity, anims, BodyHeight: 109, Petdex: petdex,
            AnchorScale: anims.ImagePixels ? 1 : 2), new Random(seed));
    }

    private static World Desktop() => World.Build([Screen], [new WorldWindow(1, new PxRect(500, 450, 1200, 1040))]);

    /// <summary>Runs a pet for a while, thrown about every two minutes, and counts how often each frame came up.</summary>
    private static Dictionary<int, int> Watch(PetBrain pet, int minutes)
    {
        var world = Desktop();
        var seen = new Dictionary<int, int>();
        var last = 0;
        pet.Spawn(300, 500);
        for (var i = 0; i < minutes * 60 * ShimejiFrames.TickRate; i++)
        {
            if (i % 3000 == 2999) { pet.BeginDrag(300, 300); for (var k = 0; k < 60; k++) { pet.DragTo(300 + k * 3 % 90, 300); pet.Step(world); } pet.EndDrag(3, -8, world); }
            pet.Step(world);
            if (pet.Frame != last) seen[last = pet.Frame] = seen.GetValueOrDefault(pet.Frame) + 1;
        }
        return seen;
    }

    [Theory]
    [InlineData("calm")]
    [InlineData("normal")]
    [InlineData("lively")]
    public void EveryExtraFrameOfAHanamiPack_ComesUp(string activity)
    {
        var seen = Watch(Pet(HanamiMap(), activity: activity), 240);
        int[] extras = [15, 16, 17, 20, 27, 28, 29, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 46];
        Assert.Empty(extras.Where(n => !seen.ContainsKey(n)));
    }

    [Fact]
    public void EveryFloorExtra_GetsItsTurnBeforeOneRepeats()
    {
        var pet = Pet(HanamiMap(), seed: 3);
        var world = World.Build([Screen]);
        pet.Spawn(900, 1000);
        pet.Stay = true;                                     // on the spot: only the ones that don't walk
        int[] still = [27, 28, 29, 38, 40, 41, 42, 44, 46];
        var order = new List<int>();
        var last = 0;
        for (var i = 0; i < 200_000 && order.Count < still.Length; i++)
        {
            pet.Step(world);
            if (pet.Frame != last && still.Contains(last = pet.Frame)) order.Add(last);
        }
        Assert.Equal(still, order.Order());
        Assert.Equal(900, pet.X);
    }

    [Fact]
    public void APackWithoutTheExtraFrames_BehavesAsBefore()
    {
        int[] basic = [.. Enumerable.Range(1, 14), 18, 19, 21, 22, 23, 24, 25, 26, 30, 31, 32, 33, 45];
        Assert.Empty(Watch(Pet(HanamiMap(), frames: basic), 60).Keys.Except(basic));

        // One missing frame only costs the animation that needs it.
        var seen = Watch(Pet(HanamiMap(), frames: All.Where(n => n != 35)), 120);
        Assert.DoesNotContain(34, seen.Keys);
        Assert.Contains(43, seen.Keys);
    }

    [Fact]
    public void ADefaultNumberedPack_OnlyPlaysWhatShimejiEesNumbersMean()
    {
        var seen = Watch(Pet(null), 120);
        Assert.Contains(20, seen.Keys);                      // creep
        Assert.Contains(17, seen.Keys);                      // the longer sitting animation
        Assert.Empty(seen.Keys.Where(n => n >= 34));         // carrying windows, multiplying: not things Hanami's pets do
    }

    [Fact]
    public void APackWithItsOwnNumbering_GetsNoneOfTheseByNumber_ButCanMapThem()
    {
        var map = new PetMapping { ImagePixels = true, Animations = new() { ["stand"] = One(1), ["walk"] = One(2), ["carry"] = One(5) } };
        var a = PetAnimations.FromMapping(map, 256, 256);
        Assert.Null(a.Extra("creep"));
        Assert.Null(a.Extra("sitIdle1"));
        Assert.Null(a.Extra("flop"));
        Assert.Equal(5, a.Extra("carry")![0].Frame);
        Assert.False(HanamiFrames.Matches(map));
    }

    [Fact]
    public void APacksOwnMap_WinsOverTheHanamiLayout_AndAnchorsFollowTheFrameSize()
    {
        var map = HanamiMap();
        map.Animations!["dash"] = One(9);
        var a = PetAnimations.FromMapping(map, 128, 128);
        Assert.Equal(9, Assert.Single(a.Extra("dash")!).Frame);
        Assert.Equal((64, 128), (a.Extra("carry")![0].AnchorX, a.Extra("carry")![0].AnchorY));
        Assert.Equal([40, 41, 42, 46, 44], a.Fidgets.Select(f => f[0].Frame));
    }

    [Fact]
    public void PetdexPets_KeepTheirOwnRules()
    {
        Assert.Empty(Watch(Pet(HanamiMap(), petdex: true), 60).Keys.Intersect([15, 16, 17, 20, 27, 28, 34, 35, 36, 37, 38, 39, 43]));
    }

    [Fact]
    public void APullUp_HangsFromTheTopOfTheWindow_AndEndsStandingOnIt()
    {
        var world = Desktop();
        for (var seed = 0; seed < 60; seed++)
        {
            var pet = Pet(HanamiMap(), seed);
            pet.BeginDrag(490, 700);
            pet.EndDrag(0, 0, world);
            for (var i = 0; i < 3000 && pet.State is PetState.GrabWall or PetState.ClimbWall; i++) pet.Step(world);
            if (pet.State != PetState.PullUp) continue;
            Assert.Equal((500.0, 450.0), (pet.X, pet.Y));
            Assert.Equal(36, pet.Frame);
            Assert.False(pet.Mirrored);                      // on the window's left side the art already faces the ledge
            for (var i = 0; i < 40; i++) pet.Step(world);
            Assert.Equal(PetState.Stand, pet.State);
            Assert.Equal((SurfaceKind.Floor, 1L), (pet.Surface!.Kind, pet.Surface.Owner));
            return;
        }
        Assert.Fail("no pull-up in 60 climbs");
    }

    [Fact]
    public void AClick_SometimesWaves()
    {
        var world = World.Build([Screen]);
        var waves = 0;
        for (var seed = 0; seed < 40; seed++)
        {
            var pet = Pet(HanamiMap(), seed);
            pet.Spawn(900, 1035);
            for (var i = 0; i < 60 && pet.State is PetState.Fall or PetState.Land; i++) pet.Step(world);
            pet.Click();
            if (pet.State == PetState.React && pet.Frame == 29) waves++;
        }
        Assert.InRange(waves, 8, 32);
    }

    [Fact]
    public void ActionsXml_CreepAndSpinHeadAreRead()
    {
        const string xml = """
            <Mascot><ActionList>
              <Action Name="Creep" Type="Move"><Animation><Pose Image="/shime7.png" ImageAnchor="64,128" Velocity="-2,0" Duration="5"/></Animation></Action>
              <Action Name="SitAndSpinHead" Type="Animate"><Animation><Pose Image="/shime8.png" ImageAnchor="64,128" Velocity="0,0" Duration="5"/></Animation></Action>
            </ActionList></Mascot>
            """;
        var a = PetAnimations.FromMapping(PetAnimations.MappingFromActionsXml(xml), 128, 128);
        Assert.Equal(7, a.Extra("creep")![0].Frame);
        Assert.Equal(8, a.Extra("sitIdle1")![0].Frame);
    }
}
