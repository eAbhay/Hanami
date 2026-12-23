namespace Hanami.Core.Pets;

/// <summary>
/// The extra frames of a Hanami Shimeji pack. Those packs all draw their 46 frames to one plan, which gives a meaning to
/// numbers Shimeji-ee uses differently (15–17, 27–29, 34–46), but the packs published so far only map some of them. A pack is
/// recognised by its map (<see cref="Matches"/>), so one already in the library gets the rest without a re-import; an
/// animation the pack maps itself always wins.
/// </summary>
public static class HanamiFrames
{
    /// <summary>The canvas the anchors below are for; other sizes are scaled.</summary>
    private const double Canvas = 256;

    // Anchors: feet at the bottom centre; on a wall the paws are at x 24; the pull-up holds the ledge with the hands.
    private static Pose Floor(int frame, int ticks, int vx = 0) => new(frame, ticks, 128, 256, vx, 0);
    private static Pose Wall(int frame, int ticks, int vy = 0) => new(frame, ticks, 24, 256, 0, vy);

    public static readonly IReadOnlyDictionary<string, Pose[]> Extras = new Dictionary<string, Pose[]>
    {
        ["fidget5"] = [Floor(44, 50)],                                   // head tilted, or showing something off
        ["sitIdle1"] = [Floor(27, 75)],                                  // sits grumpily, arms crossed
        ["sitIdle2"] = [Floor(28, 75)],                                  // sits swinging a leg
        ["creep"] = [Floor(20, 28), Floor(20, 4, -2), Floor(21, 4, -2), Floor(21, 4, -1), Floor(21, 24)],
        ["carry"] = [Floor(34, 8, -2), Floor(35, 8, -2)],                // trots with a parcel (an orb, a turret …)
        ["dash"] = [Floor(42, 10), Floor(43, 20, -8)],                   // crouches, then shoots off
        ["flop"] = [Floor(38, 40), Floor(39, 60)],                       // flat on its face, then on its back
        ["wallLook"] = [Wall(13, 25), Wall(15, 50)],
        ["wallSlide"] = [Wall(16, 10, 3)],
        ["wallLeap"] = [new(17, 250, 128, 256, 0, 0)],
        // Drawn facing right with the ledge at the upper right, so mirrored the other way round from the rest.
        ["pullUp"] = [new(36, 20, 248, 8, 0, 0, Mirror: true), new(37, 10, 248, 40, 0, 0, Mirror: true), new(37, 10, 248, 110, 0, 0, Mirror: true)],
    };

    /// <summary>Whether a pack's map is the one every Hanami Shimeji pack carries: these frames for the wave and the four fidgets, on the default stand and walk.</summary>
    public static bool Matches(PetMapping mapping)
    {
        if (mapping is not { ImagePixels: true, Animations: { } a } || a.ContainsKey("stand") || a.ContainsKey("walk")) return false;
        bool Is(string name, int frame) => a.TryGetValue(name, out var poses) && poses is { Count: 1 } && poses[0].Frame == frame;
        return Is("wave", 29) && Is("fidget1", 40) && Is("fidget2", 41) && Is("fidget3", 42) && Is("fidget4", 46);
    }

    /// <summary>The extra animations with their anchors for a pack's frame size.</summary>
    public static IEnumerable<(string Name, Pose[] Poses)> For(int frameWidth, int frameHeight) =>
        Extras.Select(e => (e.Key, e.Value.Select(p => p with
        {
            AnchorX = (int)Math.Round(p.AnchorX * frameWidth / Canvas),
            AnchorY = (int)Math.Round(p.AnchorY * frameHeight / Canvas),
        }).ToArray()));
}
