using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>What the builder puts at one model position.</summary>
public sealed class BuildEntry
{
    public BlockPos Pos;

    public Block Block;

    /// <summary>The chisel cannot work this block (stairs, doors…): the builder is the only one placing it.</summary>
    public bool NonChisel;

    /// <summary>Sand, gravel…: falls without support, so it is placed after everything else.</summary>
    public bool Falling;

    /// <summary>Stairs, slabs: chiselled they keep only their own half (slabs are turned to the half the model needs).</summary>
    public bool Partial;

    /// <summary>The model's exact chisel shape here (every voxel has a material): a ready chisel block of it is placed first.</summary>
    public bool HasShape;

    public ChiselShape Shape;

    /// <summary>
    /// Rock or ore that stays a whole block, with no model neighbour left as a whole block that holds it: the first
    /// chisel stroke next to it would make it fall (<see cref="FloatingSupport"/>), so a chisel block of it is placed instead.
    /// </summary>
    public bool MayFloat;

    /// <summary>Sides (bit = BlockFacing index) whose neighbour is not part of the model: the world there may still hold it.</summary>
    public byte OutsideSides;
}

/// <summary>Result of planning a build for the current model placement.</summary>
public sealed class BuildPlan
{
    public List<BuildEntry> Entries = new List<BuildEntry>();

    /// <summary>Full single-material positions of non-chisel blocks: the chisel phase leaves them alone.</summary>
    public HashSet<BlockPos> NonChiselPositions = new HashSet<BlockPos>();

    /// <summary>Positions without any material (unassigned colours, filling off).</summary>
    public int NoMaterial;

    /// <summary>Non-chisel blocks left out because placing them is switched off.</summary>
    public int NonChiselLeftOut;

    /// <summary>Mapping for the chisel phase: rules applied, non-chisel blocks taken out.</summary>
    public MaterialMapping ChiselMapping;

    /// <summary>
    /// Positions where the builder placed a ready chisel block of the model's shape: the chisel phase leaves
    /// them alone.
    /// </summary>
    public HashSet<BlockPos> ReadyPlaced = new HashSet<BlockPos>();

    /// <summary>Shared build: this player's part (<see cref="Entries"/> holds only it); null = the whole model.</summary>
    public ModelPart Part;

    /// <summary>
    /// Built from the top layer down. Blocks that need something under them (<see cref="NeedsSupport"/>) still come
    /// last and bottom up, when what holds them is there.
    /// </summary>
    public bool TopDown;

    /// <summary>The entry waits for the rest of the build and goes bottom up, whatever the direction.</summary>
    public bool NeedsSupport(BuildEntry e) => e.Falling || (TopDown && e.NonChisel);

    /// <summary>
    /// Build order: layer by layer in the plan's direction, then in rows; what needs support last and bottom up,
    /// when what holds it is already there.
    /// </summary>
    internal void SortEntries()
    {
        Entries.Sort(delegate (BuildEntry a, BuildEntry b)
        {
            bool late = NeedsSupport(a);
            int c = late.CompareTo(NeedsSupport(b));
            if (c != 0)
            {
                return c;
            }
            c = (TopDown && !late) ? b.Pos.Y.CompareTo(a.Pos.Y) : a.Pos.Y.CompareTo(b.Pos.Y);
            if (c != 0)
            {
                return c;
            }
            c = a.Pos.X.CompareTo(b.Pos.X);
            return (c != 0) ? c : a.Pos.Z.CompareTo(b.Pos.Z);
        });
    }
}

/// <summary>
/// Plans the builder phase: every model position gets one whole block of its main material (the
/// material with the most voxels in it), with the material rules applied. The chisel phase then only
/// has to cut the shape and add the other materials — like placing a schematic in block mode first and
/// chiselling over it, but without loading the projection twice.
/// </summary>
public static class BuildPlanner
{
    public static void ComputeAsync(ICoreClientAPI capi, VoxelsStorage storage, MaterialMapping effective, Action<BuildPlan> onDone, Action<Exception> onError = null)
    {
        if (storage == null)
        {
            onDone(new BuildPlan());
            return;
        }
        ModSettings s = ModSettings.Instance;
        // Block lookups and chisel tests need the game API: main thread, at most 256 of them.
        Block[] blocks = new Block[256];
        bool[] nonChisel = new bool[256];
        // Stairs, slabs: chisellable, but a whole block of another material is the better base.
        bool[] partial = new bool[256];
        // Sand, gravel…: a placed block can fall away before it is chiselled, so anything else is the better base.
        bool[] falling = new bool[256];
        // Slabs that turn to any of the six sides: every turn and the half of the block it fills.
        Block[][] turns = new Block[256][];
        bool[][][] turnShapes = new bool[256][][];
        MaterialMapping chiselMapping = new MaterialMapping { CaptureFacing = effective?.CaptureFacing ?? 3 };
        if (effective != null)
        {
            foreach (KeyValuePair<byte, string> kv in effective.Assignments)
            {
                Block b = capi.World.GetBlock(new AssetLocation(kv.Value));
                if (b == null || b.Id == 0)
                {
                    continue;
                }
                blocks[kv.Key] = b;
                partial[kv.Key] = IsPartialBlock(b);
                falling[kv.Key] = IsFallingBlock(b);
                if (partial[kv.Key])
                {
                    TurnsOf(capi, b, out turns[kv.Key], out turnShapes[kv.Key]);
                }
                nonChisel[kv.Key] = OnlyWhole(capi, b);
                // Every material stays in the chisel mapping. A colour missing from it counts as "any material" for
                // the conveyor and its verification, so the block's own material would be left there and taken
                // as right. Whole non-chisel blocks are left out through NonChiselPositions instead.
                chiselMapping.Assignments[kv.Key] = kv.Value;
            }
        }
        // Material hashes per palette index, for matching ready chisel blocks from the inventory
        // the same way the chisel phase checks a block (0 = no block: the block's own material).
        ulong[] codeHash = new ulong[256];
        bool[] unusable = new bool[256];
        for (int k = 0; k < 256; k++)
        {
            if (blocks[k] == null)
            {
                continue;
            }
            unusable[k] = nonChisel[k];
            codeHash[k] = ChiselSignature.MaterialHash(blocks[k]);
        }
        bool fillUnassigned = s.BuilderFillUnassigned;
        bool placeNonChisel = s.BuilderPlaceNonChisel;
        int shareParts = s.ShareParts;
        int sharePart = s.SharePart;
        bool shareByBlocks = s.ShareByBlocks;
        bool topDown = s.BuildTopDown;
        BackgroundWork.Run(capi, delegate
        {
            storage.EnsureModel();
            // Positions without a material get the model's most used (chisellable) material.
            int fallback = -1;
            if (fillUnassigned)
            {
                int best = -1;
                bool bestFalls = true;
                foreach (KeyValuePair<byte, int> kv in storage.GetPaletteUsage().BlocksPerIndex())
                {
                    if (blocks[kv.Key] == null || nonChisel[kv.Key])
                    {
                        continue;
                    }
                    // A material that stays put wins over a more used one that falls.
                    bool falls = falling[kv.Key];
                    if ((bestFalls && !falls) || (falls == bestFalls && kv.Value > best))
                    {
                        best = kv.Value;
                        bestFalls = falls;
                        fallback = kv.Key;
                    }
                }
            }
            KeyValuePair<BlockPos, VoxelBlockData>[] list = new List<KeyValuePair<BlockPos, VoxelBlockData>>(storage.GetVoxelBlocksReadOnly()).ToArray();
            int[] main = new int[list.Length];
            bool[] fullSingle = new bool[list.Length];
            bool[] hasShape = new bool[list.Length];
            ChiselShape[] shapes = new ChiselShape[list.Length];
            Block[] chosen = new Block[list.Length];
            Parallel.For(0, list.Length, delegate (int i)
            {
                int idx = MainIndex(list[i].Value, blocks, partial, falling, fallback, out fullSingle[i]);
                main[i] = idx;
                if (idx < 0)
                {
                    return;
                }
                // A slab is turned so that its half holds as much of the model as it can.
                chosen[i] = (turns[idx] != null) ? BestTurn(list[i].Value, turns[idx], turnShapes[idx], blocks[idx]) : blocks[idx];
                if (nonChisel[idx])
                {
                    return;
                }
                ulong baseHash = ChiselSignature.MaterialHash(chosen[i]);
                hasShape[i] = ChiselSignature.TryFromModel(list[i].Value, codeHash, unusable, baseHash, out shapes[i]);
            });
            BuildPlan plan = new BuildPlan { ChiselMapping = chiselMapping, TopDown = topDown };
            // What stays a plain block after the chisel phase: a whole block of one material that is placed as it is.
            // Everything else in the model ends up a chisel block, and a chisel block holds nothing.
            Dictionary<BlockPos, Block> staysPlain = new Dictionary<BlockPos, Block>();
            for (int i = 0; i < list.Length; i++)
            {
                // Sand and gravel are placed as chisel blocks in creative: they are not counted as holding.
                if (main[i] >= 0 && fullSingle[i] && !falling[main[i]] && (placeNonChisel || !nonChisel[main[i]]))
                {
                    staysPlain[list[i].Key] = chosen[i];
                }
            }
            IReadOnlyDictionary<BlockPos, VoxelBlockData> modelBlocks = storage.GetVoxelBlocksReadOnly();
            for (int i = 0; i < list.Length; i++)
            {
                int idx = main[i];
                if (idx < 0)
                {
                    plan.NoMaterial++;
                    continue;
                }
                bool nc = nonChisel[idx];
                if (nc && fullSingle[i])
                {
                    plan.NonChiselPositions.Add(list[i].Key);
                }
                if (nc && !placeNonChisel)
                {
                    plan.NonChiselLeftOut++;
                    continue;
                }
                plan.Entries.Add(new BuildEntry
                {
                    Pos = list[i].Key,
                    Block = chosen[i],
                    NonChisel = nc,
                    Falling = falling[idx],
                    Partial = partial[idx],
                    HasShape = hasShape[i],
                    Shape = shapes[i]
                });
                BuildEntry added = plan.Entries[plan.Entries.Count - 1];
                if (!nc && staysPlain.ContainsKey(added.Pos) && FloatingSupport.BreaksIfFloating(added.Block))
                {
                    bool held = false;
                    byte outside = 0;
                    foreach (BlockFacing f in BlockFacing.ALLFACES)
                    {
                        BlockPos n = added.Pos.AddCopy(f);
                        if (staysPlain.TryGetValue(n, out Block nb))
                        {
                            held |= FloatingSupport.Holds(nb, f);
                        }
                        else if (!modelBlocks.ContainsKey(n))
                        {
                            outside |= (byte)(1 << f.Index);
                        }
                    }
                    added.MayFloat = !held;
                    added.OutsideSides = outside;
                }
            }
            // Shared build: everything above is worked out for the whole model (a neighbour in another part still
            // holds a block), then only this player's positions are kept.
            plan.Part = BuildShare.PartsOf(storage, shareParts, shareByBlocks)?[sharePart - 1];
            if (plan.Part != null)
            {
                ShareRegion region = plan.Part.Region;
                plan.Entries.RemoveAll(e => !region.Contains(e.Pos));
            }
            plan.SortEntries();
            return plan;
        }, onDone, onError);
    }

    /// <summary>The chisel can't take the block: it is placed whole or not at all.</summary>
    internal static bool OnlyWhole(ICoreClientAPI capi, Block b)
    {
        bool canChisel = b.Attributes?["canChisel"].AsBool(false) == true;
        return !canChisel && !BlockColorPicker.IsBlockChisellable(capi, b) && !CopyModeManager.IsChiselableFullBlock(capi, b);
    }

    private static readonly string[] SixSides = new string[6] { "north", "east", "south", "west", "up", "down" };

    /// <summary>
    /// The six turns of a slab that can face any side ("rot" variant, OmniRotatable), each with the voxels its
    /// collision box fills; nothing for other blocks.
    /// </summary>
    private static void TurnsOf(ICoreClientAPI capi, Block b, out Block[] blocks, out bool[][] shapes)
    {
        blocks = null;
        shapes = null;
        try
        {
            if (b.Variant == null || !b.Variant.ContainsKey("rot") || !HasBehaviorNamed(b, "BlockBehaviorOmniRotatable"))
            {
                return;
            }
            List<Block> bl = new List<Block>();
            List<bool[]> sh = new List<bool[]>();
            foreach (string side in SixSides)
            {
                Block v = capi.World.GetBlock(b.CodeWithVariant("rot", side));
                bool[] mask = (v != null && v.Id != 0) ? SchematicConverter.ShapeFromBoxes(v.CollisionBoxes, out int _) : null;
                if (mask != null)
                {
                    bl.Add(v);
                    sh.Add(mask);
                }
            }
            if (bl.Count > 1)
            {
                blocks = bl.ToArray();
                shapes = sh.ToArray();
            }
        }
        catch
        {
            blocks = null;
            shapes = null;
        }
    }

    /// <summary>
    /// The model's own turn as long as its half holds at least one model voxel: the chisel adds the rest, and the block
    /// keeps one material (another turn would stay in its material list, and cost a second slab in survival).
    /// Otherwise the turn whose half holds the most model voxels, then the one with the least to cut away.
    /// </summary>
    private static Block BestTurn(VoxelBlockData d, Block[] blocks, bool[][] shapes, Block own)
    {
        int best = 0;
        int bestIn = -1;
        int bestOut = int.MaxValue;
        for (int t = 0; t < blocks.Length; t++)
        {
            bool[] mask = shapes[t];
            int inside = 0;
            int outside = 0;
            for (int x = 0; x < 16; x++)
            {
                for (int y = 0; y < 16; y++)
                {
                    for (int z = 0; z < 16; z++)
                    {
                        if (!mask[(x * 16 + y) * 16 + z])
                        {
                            continue;
                        }
                        if (d.Voxels[x, y, z])
                        {
                            inside++;
                        }
                        else
                        {
                            outside++;
                        }
                    }
                }
            }
            if (inside > 0 && own != null && blocks[t].Id == own.Id)
            {
                return blocks[t];
            }
            if (inside > bestIn || (inside == bestIn && outside < bestOut))
            {
                best = t;
                bestIn = inside;
                bestOut = outside;
            }
        }
        return blocks[best];
    }

    internal static bool HasBehaviorNamed(Block b, string name)
    {
        if (b?.BlockBehaviors == null)
        {
            return false;
        }
        foreach (BlockBehavior bh in b.BlockBehaviors)
        {
            if (bh?.GetType().Name == name)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Sand, gravel…: the block falls when nothing holds it (matched by behaviour name, like the decor test).</summary>
    private static bool IsFallingBlock(Block b)
    {
        try
        {
            if (b.BlockBehaviors == null)
            {
                return false;
            }
            foreach (BlockBehavior behavior in b.BlockBehaviors)
            {
                if (behavior?.GetType().Name == "BlockBehaviorUnstableFalling")
                {
                    return true;
                }
            }
        }
        catch
        {
        }
        return false;
    }

    /// <summary>The block is less than a whole cube (stairs, slab): its collision boxes don't fill the block.</summary>
    private static bool IsPartialBlock(Block b)
    {
        try
        {
            if (b.Attributes?["chiselShapeFromCollisionBox"].AsBool(false) == true)
            {
                return true;
            }
            Cuboidf[] boxes = b.CollisionBoxes;
            if (boxes == null || boxes.Length == 0)
            {
                return false;
            }
            if (boxes.Length > 1)
            {
                return true;
            }
            Cuboidf c = boxes[0];
            return c.X1 > 0.01f || c.Y1 > 0.01f || c.Z1 > 0.01f || c.X2 < 0.99f || c.Y2 < 0.99f || c.Z2 < 0.99f;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Palette index with the most voxels that has a block. Whole blocks come first, then stairs and slabs,
    /// falling blocks (sand, gravel) last — each only when the position has nothing better; -1 when none (and no fallback).
    /// </summary>
    private static int MainIndex(VoxelBlockData d, Block[] blocks, bool[] partial, bool[] falling, int fallback, out bool fullSingle)
    {
        fullSingle = false;
        if (d == null || d.VoxelCount == 0)
        {
            return -1;
        }
        Span<int> count = stackalloc int[256];
        count.Clear();
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    if (d.Voxels[x, y, z])
                    {
                        count[d.MaterialIndex[x, y, z]]++;
                    }
                }
            }
        }
        // Tier 0: whole blocks that stay put, 1: stairs and slabs, 2: falling blocks.
        Span<int> best = stackalloc int[3] { -1, -1, -1 };
        Span<int> bestN = stackalloc int[3];
        int kinds = 0;
        for (int i = 0; i < 256; i++)
        {
            if (count[i] == 0)
            {
                continue;
            }
            kinds++;
            if (blocks[i] == null)
            {
                continue;
            }
            int tier = falling[i] ? 2 : (partial[i] ? 1 : 0);
            if (count[i] > bestN[tier])
            {
                bestN[tier] = count[i];
                best[tier] = i;
            }
        }
        fullSingle = d.VoxelCount == 4096 && kinds == 1;
        for (int t = 0; t < 3; t++)
        {
            if (best[t] >= 0)
            {
                return best[t];
            }
        }
        return fallback;
    }
}

/// <summary>
/// Places whole blocks from a <see cref="BuildPlan"/> the way the player does (block in hand, place
/// packet), at its own speed and with the same server-lag pause and reach limit as breaking and
/// chiselling. Creative: the block is put into a hotbar slot directly. Survival: the block is taken
/// from the hotbar, or flipped into it from the backpack or any other own inventory; a missing block is
/// reported, and placing goes on in that layer and below it only, so the build stays bottom-up.
/// </summary>
public class BlockBuilder
{
    private sealed class Pending
    {
        public BuildEntry Entry;

        public long SentMs;

        public int Attempts;

        public bool Done;

        /// <summary>The last attempt placed a ready chisel block from the inventory.</summary>
        public bool UsedShape;

        /// <summary>The ready block placed is turned: it is turned with the chisel's rotate mode until it fits.</summary>
        public bool NeedsTurn;

        public bool Turning;

        public int TurnsSent;

        public long TurnSentMs;

        public ChiselShape TurnSeen;
    }

    /// <summary>Quarter turns at most (three cover every way the block can face).</summary>
    private const int MaxTurns = 3;

    /// <summary>Ready chisel blocks in the player's inventories, by shape (rebuilt every tick when needed).</summary>
    private Dictionary<ChiselShape, (ItemSlot Slot, int Turns)> shapeIndex;

    /// <summary>The chisel's tool mode before the builder turned blocks with it (restored when done); -1 = untouched.</summary>
    private int chiselModeBefore = -1;

    /// <summary>The chisel's "rotate" tool mode (index into ItemChisel.ToolModes).</summary>
    private const int RotateToolMode = 4;

    private bool anyShape;

    private BuildPlan plan;

    /// <summary>Makes loose rock a chisel block before a chisel block is placed next to it (see <see cref="GuardBefore"/>).</summary>
    private readonly RockGuard guard;

    private readonly HashSet<BlockPos> guardTried = new HashSet<BlockPos>();

    private const int MaxAttempts = 3;

    /// <summary>Entries looked at per tick: big builds are walked in slices.</summary>
    private const int ScanPerTick = 4096;

    private readonly ICoreClientAPI capi;

    private List<Pending> pending = new List<Pending>();

    private readonly HashSet<BlockPos> notYetPlaced = new HashSet<BlockPos>();

    private long tickId;

    private bool active;

    private bool paused;

    private float budget;

    private long lastLagMs;

    private int lastLagReported;

    private bool reachBlocked;

    private string missingReported;

    private long lastProgressMs;

    private long phaseStartMs;

    private int phaseStartDone;

    private readonly HashSet<string> missingNames = new HashSet<string>();

    private int cursor;

    private int doneSinceCompact;

    public int Total { get; private set; }

    public int Done { get; private set; }

    public int Placed { get; private set; }

    public int Occupied { get; private set; }

    public int Failed { get; private set; }

    public int Claimed { get; private set; }

    /// <summary>Of <see cref="Placed"/>: ready chisel blocks taken from the inventory.</summary>
    public int PlacedShaped { get; private set; }

    public bool IsActive => active;

    public bool IsPaused => paused;

    public event Action<float> OnProgressChanged;

    public event Action OnCompleted;

    public event Action<bool> OnReachStateChanged;

    /// <summary>The name of the missing block, <see cref="CursorBusy"/>, or null.</summary>
    public event Action<string> OnMaterialMissingChanged;

    /// <summary>Nothing is missing: an item on the cursor stops the builder.</summary>
    public const string CursorBusy = "*cursor*";

    public event Action<int> OnServerLagChanged;

    /// <summary>A position is finished (placed, or nothing more to do there).</summary>
    public event Action<BlockPos> OnPositionDone;

    public float ProgressPercent => (Total > 0) ? (Done * 100f / Total) : 100f;

    public string ProgressLabel => string.Format(CultureInfo.InvariantCulture, "{0} {1:N0} / {2:N0}", Lang.L("Building", "Стройка"), Done, Total).Replace(',', ' ');

    public BlockBuilder(ICoreClientAPI capi)
    {
        this.capi = capi;
        guard = new RockGuard(capi);
    }

    public void Start(BuildPlan plan)
    {
        Stop();
        pending = new List<Pending>();
        notYetPlaced.Clear();
        missingNames.Clear();
        this.plan = plan;
        anyShape = false;
        shapeIndex = null;
        foreach (BuildEntry e in plan?.Entries ?? new List<BuildEntry>())
        {
            pending.Add(new Pending { Entry = e });
            notYetPlaced.Add(e.Pos);
            anyShape |= e.HasShape;
        }
        Total = pending.Count;
        Done = Placed = Occupied = Failed = Claimed = PlacedShaped = 0;
        cursor = 0;
        doneSinceCompact = 0;
        budget = 0f;
        lastLagMs = 0L;
        active = true;
        paused = false;
        phaseStartMs = capi.ElapsedMilliseconds;
        phaseStartDone = 0;
        if (Total == 0)
        {
            Finish();
            return;
        }
        tickId = capi.World.RegisterGameTickListener(Tick, capi.IsSinglePlayer ? 25 : 100);
        OnProgressChanged?.Invoke(ProgressPercent);
    }

    public void Pause()
    {
        if (!active || paused)
        {
            return;
        }
        paused = true;
        UnregisterTick();
        SetReach(false);
        SetMissing(null);
        SetLag(0);
    }

    public void Resume()
    {
        if (!active || !paused)
        {
            return;
        }
        paused = false;
        budget = 0f;
        lastLagMs = capi.ElapsedMilliseconds;
        phaseStartMs = capi.ElapsedMilliseconds;
        phaseStartDone = Done;
        tickId = capi.World.RegisterGameTickListener(Tick, capi.IsSinglePlayer ? 25 : 100);
    }

    public void Stop()
    {
        if (active)
        {
            if (chiselModeBefore >= 0)
            {
                SelectChiselSlot();
                RestoreChiselMode();
            }
        }
        UnregisterTick();
        active = false;
        paused = false;
        LetGo();
        guard?.Clear();
        RockGuard.ClearWarning();
        SetReach(false);
        SetMissing(null);
        SetLag(0);
    }

    /// <summary>The builder lives as long as the world: the finished build's lists must not stay with it.</summary>
    private void LetGo()
    {
        plan = null;
        pending = new List<Pending>();
        notYetPlaced.Clear();
        notYetPlaced.TrimExcess();
        guardTried.Clear();
        guardTried.TrimExcess();
        shapeIndex = null;
    }

    private void UnregisterTick()
    {
        if (tickId != 0)
        {
            capi.World.UnregisterGameTickListener(tickId);
            tickId = 0L;
        }
    }

    public int GetEstimatedRemainingSeconds()
    {
        if (!active || Total == 0)
        {
            return -1;
        }
        int left = Total - Done;
        double bySetting = left / (double)PlacePerSecond;
        int done = Done - phaseStartDone;
        long ms = capi.ElapsedMilliseconds - phaseStartMs;
        if (done < 20 || ms < 2000)
        {
            return (int)bySetting;
        }
        return (int)Math.Max(bySetting, ms / (double)done * left / 1000.0);
    }

    private int PlacePerSecond => ModSettings.Instance.PlaceRate(capi.IsSinglePlayer);

    private void Tick(float dt)
    {
        if (!active || paused)
        {
            return;
        }
        try
        {
            TickInner(dt);
        }
        catch (Exception ex)
        {
            capi.Logger.Error("[AutoChisel] Builder tick failed: " + ex);
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.L("Builder stopped by an error: ", "Строитель остановлен из-за ошибки: ") + ex.Message);
            Stop();
        }
    }

    private void TickInner(float dt)
    {
        long now = capi.ElapsedMilliseconds;
        // Shared lag guard: the same limit that pauses breaking and chiselling.
        if (capi.World is ClientMain cm)
        {
            int lag = (int)(cm.ElapsedMilliseconds - cm.LastReceivedMilliseconds);
            if (lag > ModSettings.Instance.LagPauseMs)
            {
                lastLagMs = now;
                budget = 0f;
                SetLag(lag);
                return;
            }
        }
        SetLag(0);
        if (capi.World.Player.InventoryManager?.MouseItemSlot?.Itemstack != null && !IsCreative)
        {
            // Something on the cursor: inventory moves would fail.
            SetMissing(CursorBusy);
            return;
        }
        float rate = PlacePerSecond;
        budget = Math.Min(budget + rate * dt, Math.Max(1f, rate * 0.1f));
        if (guard.Active)
        {
            // Loose rock next to the chisel block about to be placed becomes a chisel block first.
            float free = RockGuard.PerTick;
            RockGuard.State gs = guard.Tick(ref free);
            SetReach(gs == RockGuard.State.OutOfReach);
            if (gs != RockGuard.State.Done)
            {
                return;
            }
            guard.Clear();
        }
        long timeout = capi.IsSinglePlayer ? 1500L : 3000L;
        int scanned = 0;
        bool anyInReach = false;
        bool anyOutOfReach = false;
        string missingThisTick = null;
        bool placedThisTick = false;
        bool outOfBudget = false;
        int removedDone = 0;
        // Lowest layer where a block is waiting for its material: nothing above it is placed until it gets it,
        // so the build stays bottom-up instead of going on wherever the player happens to carry the block.
        // Built top down it is the other way round: nothing below it, and none of the blocks that come last.
        int holdAboveY = int.MaxValue;
        int holdBelowY = int.MinValue;
        bool topDown = plan?.TopDown == true;
        bool GoesDown(BuildEntry x) => topDown && !plan.NeedsSupport(x);
        void Hold(BuildEntry x)
        {
            if (GoesDown(x))
            {
                holdBelowY = Math.Max(holdBelowY, x.Pos.Y);
            }
            else
            {
                holdAboveY = Math.Min(holdAboveY, x.Pos.Y);
            }
        }
        bool Held(BuildEntry x) => GoesDown(x) ? x.Pos.Y < holdBelowY : (x.Pos.Y > holdAboveY || holdBelowY != int.MinValue);
        shapeIndex = null;   // inventories may have changed since the last tick
        int n = pending.Count;
        int start = (cursor < n) ? cursor : 0;
        int last = start;
        for (int k = 0; k < n && scanned < ScanPerTick; k++)
        {
            int i = (start + k) % n;
            last = i;
            Pending p = pending[i];
            if (p.Done)
            {
                continue;
            }
            scanned++;
            BuildEntry e = p.Entry;
            Block cur = capi.World.BlockAccessor.GetBlock(e.Pos);
            if (p.UsedShape && p.NeedsTurn && cur is BlockMicroBlock)
            {
                // A turned ready block stands there: turn it with the chisel until it fits.
                if (!p.Turning)
                {
                    p.Turning = true;
                }
                if (TickTurn(p, now, ref budget, out bool finished))
                {
                    placedThisTick = true;
                }
                if (finished)
                {
                    removedDone++;
                }
                continue;
            }
            if (IsSatisfied(cur, e))
            {
                MarkDone(p, placed: p.Attempts > 0);
                removedDone++;
                continue;
            }
            if (p.Attempts > 0 && now - Math.Max(p.SentMs, lastLagMs) < timeout)
            {
                continue;   // waiting for the server's answer
            }
            if (p.Attempts >= MaxAttempts)
            {
                Failed++;
                MarkDone(p, placed: false);
                removedDone++;
                continue;
            }
            if (cur != null && cur.Id != 0 && !cur.IsReplacableBy(e.Block))
            {
                Occupied++;
                MarkDone(p, placed: false);
                removedDone++;
                continue;
            }
            if (!CanBuildHere(e.Pos))
            {
                Claimed++;
                MarkDone(p, placed: false);
                removedDone++;
                continue;
            }
            if (Held(e))
            {
                continue;
            }
            if (budget < 1f)
            {
                // Nothing placed only because this tick has no budget: not a reason to look further down the list.
                outOfBudget = true;
                continue;
            }
            if (!InReach(e.Pos, ServerReach.BreakPlaceSlack))
            {
                anyOutOfReach = true;
                continue;
            }
            anyInReach = true;
            // A ready chisel block of exactly this shape and these materials comes first: nothing left to chisel.
            Block shaped = null;
            int turns = 0;
            if (anyShape && e.HasShape)
            {
                if (TurnsFor(e.Shape) >= 0 && !RightTurnCarriedInstead(e))
                {
                    if (!GuardBefore(e.Pos))
                    {
                        break;
                    }
                    TryShapeInHand(e.Shape, out shaped, out turns);
                }
            }
            if (shaped != null)
            {
                SendPlace(e.Pos, shaped);
                TakeOneFromHand();
                p.UsedShape = true;
                p.NeedsTurn = turns > 0;
                p.Turning = false;
                p.TurnsSent = 0;
                p.Attempts++;
                p.SentMs = now;
                budget -= 1f;
                placedThisTick = true;
                continue;
            }
            p.UsedShape = false;
            p.NeedsTurn = false;
            // Sand, gravel, snow: in creative placed as a whole chisel block of that material, which holds in the
            // air and never falls (snow can't be placed without ground at all). The chisel phase works on it as usual.
            // Slabs stay slabs: the plan turns them so their half holds the model.
            // Rock and ore with nothing around to hold them once the model is chiselled: a whole chisel block of the
            // same material looks the same and never falls (creative: always; survival: when the player has one,
            // otherwise the plain block, and the chisel phase makes it a chisel block before cutting next to it).
            bool anchor = e.MayFloat && !e.NonChisel && FloatingSupport.Enabled(capi) && !HeldByWorld(e);
            if (anchor && !IsCreative && HasFullChiselOf(e.Block))
            {
                if (!GuardBefore(e.Pos))
                {
                    break;
                }
                Block sub = FullChiselInHand(e.Block);
                if (sub != null)
                {
                    SendPlace(e.Pos, sub);
                    TakeOneFromHand();
                    p.Attempts++;
                    p.SentMs = now;
                    budget -= 1f;
                    placedThisTick = true;
                    continue;
                }
            }
            Block chisel = ((e.Falling || anchor) && !e.NonChisel && IsCreative) ? ChiselBlock : null;
            if (chisel != null)
            {
                if (!GuardBefore(e.Pos))
                {
                    break;
                }
                if (!EnsureChiselInHand(e.Block))
                {
                    missingThisTick ??= SafeName(e.Block);
                    Hold(e);
                    continue;
                }
                SendPlace(e.Pos, chisel);
                p.Attempts++;
                p.SentMs = now;
                budget -= 1f;
                placedThisTick = true;
                continue;
            }
            // Falling blocks (sand, gravel) wait for the block below when that one is still to be placed.
            if (IsFalling(e.Block))
            {
                BlockPos below = e.Pos.DownCopy();
                Block under = capi.World.BlockAccessor.GetBlock(below);
                if ((under == null || under.Id == 0) && notYetPlaced.Contains(below))
                {
                    continue;
                }
            }
            Block toPlace = e.Block;
            // Top down, what will hold a rock from below is not there yet: a block without solid sides placed next to
            // it would wake it and make it break off, so the rock is made a chisel block first.
            if (topDown && !AllSidesSolid(toPlace) && !GuardBefore(e.Pos))
            {
                break;
            }
            if (!EnsureInHand(e.Block, out string missingName))
            {
                // No plain block: a whole, untouched chisel block of the same material is the same thing.
                if (!e.NonChisel && HasFullChiselOf(e.Block) && !GuardBefore(e.Pos))
                {
                    break;
                }
                Block sub = e.NonChisel ? null : FullChiselInHand(e.Block);
                if (sub == null)
                {
                    missingThisTick ??= missingName;
                    Hold(e);
                    continue;
                }
                toPlace = sub;
            }
            SendPlace(e.Pos, toPlace);
            TakeOneFromHand();
            p.Attempts++;
            p.SentMs = now;
            budget -= 1f;
            placedThisTick = true;
        }
        // Bottom-up order is kept by starting at the front again; only when the front part has nothing to
        // do from here (out of reach) does the next tick look further down the list.
        // A held layer is never skipped past: the scan starts at the front again and waits for the material there.
        // Neither is a tick without budget (multiplayer: 4 blocks/s at 10 ticks/s leaves most ticks without one) —
        // advancing then made every such tick jump 4096 entries ahead, and the build started mid-height.
        if (placedThisTick || holdAboveY != int.MaxValue || holdBelowY != int.MinValue)
        {
            cursor = 0;
        }
        else if (outOfBudget)
        {
            cursor = start;   // nothing decided this tick: the next one looks at the same place
        }
        else
        {
            cursor = (scanned >= ScanPerTick) ? (last + 1) : 0;
        }
        doneSinceCompact += removedDone;
        if (doneSinceCompact > 512)
        {
            doneSinceCompact = 0;
            pending.RemoveAll((Pending x) => x.Done);
            cursor = 0;
        }
        SetReach(!anyInReach && anyOutOfReach && !placedThisTick);
        SetMissing(missingThisTick);
        if (missingThisTick != null)
        {
            missingNames.Add(missingThisTick);
        }
        if (Done >= Total)
        {
            Finish();
            return;
        }
        if (now - lastProgressMs >= 250)
        {
            lastProgressMs = now;
            OnProgressChanged?.Invoke(ProgressPercent);
        }
    }

    private void MarkDone(Pending p, bool placed)
    {
        p.Done = true;
        Done++;
        if (placed)
        {
            Placed++;
            if (p.UsedShape)
            {
                PlacedShaped++;
                plan?.ReadyPlaced.Add(p.Entry.Pos);
            }
            else
            {
                // A plain block went where a ready one stood in the saved run: it has to be chiselled.
                plan?.ReadyPlaced.Remove(p.Entry.Pos);
            }
        }
        notYetPlaced.Remove(p.Entry.Pos);
        OnPositionDone?.Invoke(p.Entry.Pos);
    }

    private void Finish()
    {
        UnregisterTick();
        active = false;
        RockGuard.ClearWarning();
        SetReach(false);
        SetMissing(null);
        SetLag(0);
        // The chisel phase needs the chisel in hand again.
        SelectChiselSlot();
        RestoreChiselMode();
        List<string> parts = new List<string>();
        if (Occupied > 0)
        {
            parts.Add(string.Format(Lang.L("{0} positions were taken by other blocks", "{0} позиций заняты другими блоками"), Occupied));
        }
        if (Failed > 0)
        {
            parts.Add(string.Format(Lang.L("{0} blocks were refused by the server", "{0} блоков сервер не поставил"), Failed));
        }
        if (Claimed > 0)
        {
            parts.Add(string.Format(Lang.L("{0} positions are on claimed land", "{0} позиций на чужом привате"), Claimed));
        }
        string shapedNote = (PlacedShaped > 0) ? (" " + string.Format(Lang.L("Of them ready chisel blocks: {0}.", "Из них готовых чизел-блоков: {0}."), PlacedShaped)) : "";
        LetGo();
        capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("Builder: {0} blocks placed.", "Строитель: поставлено блоков: {0}."), Placed) + shapedNote + ((parts.Count > 0) ? (" " + string.Join("; ", parts) + ".") : ""));
        OnProgressChanged?.Invoke(100f);
        OnCompleted?.Invoke();
    }

    // ---------------------------------------------------------------- world checks

    private bool IsCreative => capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;

    /// <summary>The wanted block (or the same block turned another way, or a chisel block of it) stands there.</summary>
    /// <summary>
    /// A block of another material stands where this entry goes (soil where a brick belongs): the builder
    /// would skip it as occupied, so it has to be broken first. Chisel blocks are left to the chisel phase.
    /// </summary>
    public static bool NeedsClearing(Block cur, BuildEntry e)
    {
        return cur != null && cur.Id != 0 && !cur.IsLiquid() && !IsSatisfied(cur, e) && !cur.IsReplacableBy(e.Block);
    }

    private static bool IsSatisfied(Block cur, BuildEntry e)
    {
        if (cur == null || cur.Id == 0)
        {
            return false;
        }
        if (cur.Id == e.Block.Id)
        {
            return true;
        }
        if (cur is BlockMicroBlock)
        {
            return true;   // already a chisel block: the chisel phase takes it from here
        }
        // Turned the other way by the server (logs, stairs…): accepted instead of retried forever.
        return (e.NonChisel || HasOrientation(e.Block)) && FamilyKey(cur) == FamilyKey(e.Block);
    }

    private static readonly HashSet<string> OrientationGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "horizontalorientation", "orientation", "side", "rotation", "verticalorientation", "facing", "v", "h", "axis", "rot"
    };

    /// <summary>
    /// Fences, gates and panes keep their sides under "type" ("n", "ew", "nesw", "empty"); a gate's knob and whether it
    /// is open also depend on what stands around when it is placed.
    /// </summary>
    private static bool IsSidesOnly(string key, string value)
    {
        switch (key)
        {
            case "type":
                return value == "empty" || (!string.IsNullOrEmpty(value) && value.Length <= 4 && value.Trim('n', 'e', 's', 'w').Length == 0);
            case "knobOrientation":
                return true;
            case "state":
                return value == "opened" || value == "closed";
        }
        return false;
    }

    /// <summary>Block code without its orientation parts: "stairs-north" and "stairs-east" are one family.</summary>
    internal static string FamilyKey(Block b)
    {
        if (b?.Code == null)
        {
            return "";
        }
        if (b.Variant == null || b.Variant.Count == 0)
        {
            return b.Code.ToString();
        }
        List<string> parts = new List<string> { b.Code.Domain + ":" + b.Code.FirstCodePart() };
        foreach (KeyValuePair<string, string> kv in b.Variant)
        {
            if (!OrientationGroups.Contains(kv.Key) && !IsSidesOnly(kv.Key, kv.Value))
            {
                parts.Add(kv.Value);
            }
        }
        return string.Join("-", parts);
    }

    private static bool IsFalling(Block b)
    {
        if (b?.BlockBehaviors == null)
        {
            return false;
        }
        foreach (BlockBehavior bh in b.BlockBehaviors)
        {
            if (bh != null && bh.GetType().Name.Contains("Falling"))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Before a chisel block goes to <paramref name="pos"/>: plain rock next to it that nothing holds would break
    /// off the moment it is placed (the placement updates its neighbours, and a chisel block holds nothing). Such
    /// rock is made a chisel block first — the guard runs over the next ticks, then the entry is tried again.
    /// False while the guard has work to do.
    /// </summary>
    private bool GuardBefore(BlockPos pos)
    {
        if (!FloatingSupport.Enabled(capi))
        {
            return true;
        }
        IBlockAccessor ba = capi.World.BlockAccessor;
        System.Func<BlockPos, Block> current = (BlockPos p) => ba.GetBlock(p);
        System.Func<BlockPos, bool> unknown = (BlockPos p) => ba.GetChunkAtBlockPos(p) == null;
        List<BlockPos> loose = FloatingSupport.AtRisk(new HashSet<BlockPos> { pos }, current, unknown);
        // Rock tried once already (the server refused it): placing goes on rather than trying forever.
        loose.RemoveAll((BlockPos p) => !guardTried.Add(p));
        if (loose.Count == 0)
        {
            return true;
        }
        guard.Load(loose);
        capi.Logger.Notification("[AutoChisel] builder: loose rock next to " + pos + " becomes a chisel block first: " + string.Join("; ", loose));
        return false;
    }

    private static bool AllSidesSolid(Block b)
    {
        foreach (BlockFacing f in BlockFacing.ALLFACES)
        {
            if (!b.SideSolid[f.Index])
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The player has a chisel block the builder may put in place of this material (nothing is moved).</summary>
    private bool HasFullChiselOf(Block material)
    {
        IInventory hotbar = capi.World.Player.InventoryManager?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return false;
        }
        bool mixed = ModSettings.Instance.UseMixedChiselBlocks;
        bool Fits(ItemStack s) => IsFullChiselOf(s, material) || (mixed && IsFullChiselOf(s, material, mixed: true));
        for (int i = 0; i < Math.Min(hotbar.Count, 10); i++)
        {
            if (Fits(hotbar[i]?.Itemstack))
            {
                return true;
            }
        }
        return FindInInventories(Fits, hotbar) != null;
    }

    /// <summary>A world block next to the model (not part of it) has a solid side towards the entry: it holds the block.</summary>
    private bool HeldByWorld(BuildEntry e)
    {
        if (e.OutsideSides == 0)
        {
            return false;
        }
        foreach (BlockFacing f in BlockFacing.ALLFACES)
        {
            if ((e.OutsideSides & (1 << f.Index)) == 0)
            {
                continue;
            }
            BlockPos n = e.Pos.AddCopy(f);
            if (capi.World.BlockAccessor.GetChunkAtBlockPos(n) == null || FloatingSupport.Holds(capi.World.BlockAccessor.GetBlock(n), f))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The server's range check (<see cref="ServerReach"/>) with the slack of the packet that will be sent.</summary>
    private bool InReach(BlockPos pos, float slack)
    {
        return ServerReach.InReach(capi, pos, slack);
    }

    private bool CanBuildHere(BlockPos pos)
    {
        try
        {
            IClientPlayer player = capi.World.Player;
            if (player != null && capi.World.Claims != null && capi.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) != EnumWorldAccessResponse.Granted)
            {
                return false;
            }
        }
        catch
        {
        }
        return true;
    }

    // ---------------------------------------------------------------- block in hand

    /// <summary>Hotbar slot the builder uses: never the chisel's, an empty or block slot preferred.</summary>
    private int BuilderSlot()
    {
        IInventory hotbar = capi.World.Player.InventoryManager?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return -1;
        }
        int active = capi.World.Player.InventoryManager.ActiveHotbarSlotNumber;
        int count = Math.Min(hotbar.Count, 10);
        bool IsChisel(int i) => hotbar[i]?.Itemstack?.Collectible is ItemChisel;
        if (active >= 0 && active < count && !IsChisel(active) && (hotbar[active].Empty || hotbar[active].Itemstack.Class == EnumItemClass.Block))
        {
            return active;
        }
        for (int i = 0; i < count; i++)
        {
            if (hotbar[i] != null && hotbar[i].Empty)
            {
                return i;
            }
        }
        for (int i = 0; i < count; i++)
        {
            if (!IsChisel(i) && hotbar[i]?.Itemstack?.Class == EnumItemClass.Block)
            {
                return i;
            }
        }
        for (int i = 0; i < count; i++)
        {
            if (!IsChisel(i))
            {
                return i;
            }
        }
        return -1;
    }

    private bool Matches(ItemStack stack, Block want)
    {
        Block b = stack?.Block;
        if (b == null || stack.StackSize <= 0)
        {
            return false;
        }
        if (b.Id == want.Id)
        {
            return true;
        }
        // Creative can take any variant: a block that is placed just as it is held has to be the right one.
        if (IsCreative && !TurnsWhenPlaced(want))
        {
            return false;
        }
        // Oriented blocks: any rotation of the same block; the server turns it on placement.
        return FamilyKey(b) == FamilyKey(want) && b.Code.Path != want.Code.Path && b.Variant != null && b.Variant.Count > 0 && HasOrientation(want);
    }

    private readonly Dictionary<int, bool> turnsWhenPlaced = new Dictionary<int, bool>();

    /// <summary>
    /// The block (or one of its behaviours) has its own placing, where it picks its turn. Grown logs and palisade
    /// stakes have none: they stand the way they are held.
    /// </summary>
    private bool TurnsWhenPlaced(Block b)
    {
        if (turnsWhenPlaced.TryGetValue(b.Id, out bool known))
        {
            return known;
        }
        bool Own(Type type, Type root)
        {
            foreach (System.Reflection.MethodInfo m in type.GetMethods())
            {
                if ((m.Name == "TryPlaceBlock" || m.Name == "DoPlaceBlock") && m.DeclaringType != root)
                {
                    return true;
                }
            }
            return false;
        }
        bool own = Own(b.GetType(), typeof(Block));
        foreach (BlockBehavior bh in b.BlockBehaviors ?? new BlockBehavior[0])
        {
            own |= bh != null && Own(bh.GetType(), typeof(BlockBehavior));
        }
        turnsWhenPlaced[b.Id] = own;
        return own;
    }

    private static bool HasOrientation(Block b)
    {
        if (b?.Variant == null)
        {
            return false;
        }
        foreach (string k in b.Variant.Keys)
        {
            if (OrientationGroups.Contains(k) || (k == "type" && IsSidesOnly(k, b.Variant[k])))
            {
                return true;
            }
        }
        return false;
    }

    private bool EnsureInHand(Block want, out string missingName)
    {
        missingName = null;
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            missingName = SafeName(want);
            return false;
        }
        ItemSlot activeSlot = inv.ActiveHotbarSlot;
        if (Matches(activeSlot?.Itemstack, want))
        {
            return true;
        }
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            if (Matches(hotbar[i]?.Itemstack, want))
            {
                inv.ActiveHotbarSlotNumber = i;
                return true;
            }
        }
        int slot = BuilderSlot();
        if (slot < 0)
        {
            missingName = SafeName(want);
            return false;
        }
        if (IsCreative)
        {
            if (!(hotbar is InventoryBase hb))
            {
                return false;
            }
            ItemStack stack = new ItemStack(want, Math.Max(1, want.MaxStackSize));
            hb[slot].Itemstack = stack;
            hb[slot].MarkDirty();
            SendCreativeStack(hb, slot, stack);
            inv.ActiveHotbarSlotNumber = slot;
            return true;
        }
        // Survival: bring the block from the backpack (or any other own inventory) into the builder slot.
        ItemSlot source = FindInInventories(want, hotbar);
        if (source == null)
        {
            missingName = SafeName(want);
            return false;
        }
        if (!(hotbar is InventoryBase hotbarInv))
        {
            return false;
        }
        object packet = hotbarInv.TryFlipItems(slot, source);
        if (packet != null)
        {
            capi.Network.SendPacketClient(packet);
        }
        if (!Matches(hotbar[slot]?.Itemstack, want))
        {
            missingName = SafeName(want);
            return false;
        }
        inv.ActiveHotbarSlotNumber = slot;
        return true;
    }

    /// <summary>
    /// Survival: the server takes one from the stack; count it here too so the next packet isn't sent
    /// with an empty hand before the inventory update arrives.
    /// </summary>
    private void TakeOneFromHand()
    {
        if (IsCreative)
        {
            return;
        }
        ItemSlot hand = capi.World.Player.InventoryManager.ActiveHotbarSlot;
        if (hand?.Itemstack != null)
        {
            hand.Itemstack.StackSize--;
            if (hand.Itemstack.StackSize <= 0)
            {
                hand.Itemstack = null;
            }
        }
    }

    /// <summary>Ready chisel blocks the player has, by shape: hotbar first, then the backpack and other own inventories.</summary>
    private Dictionary<ChiselShape, (ItemSlot Slot, int Turns)> ShapeIndex()
    {
        if (shapeIndex != null)
        {
            return shapeIndex;
        }
        shapeIndex = new Dictionary<ChiselShape, (ItemSlot, int)>();
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return shapeIndex;
        }
        List<(ItemSlot slot, bool needTake)> slots = new List<(ItemSlot, bool)>();
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            slots.Add((hotbar[i], false));
        }
        IInventory backpack = inv.GetOwnInventory("backpack");
        AddAll(backpack);
        foreach (KeyValuePair<string, IInventory> kv in inv.Inventories)
        {
            if (kv.Value == null || kv.Value == hotbar || kv.Value == backpack || (kv.Key != null && (kv.Key.Contains("creative") || kv.Key.Contains("mouse") || kv.Key.Contains("craftinggrid"))))
            {
                continue;
            }
            AddAll(kv.Value);
        }
        // Blocks that fit as they are first; turned ones only for shapes nothing fits unturned.
        for (int q = 0; q < 4; q++)
        {
            foreach ((ItemSlot s, bool needTake) in slots)
            {
                if (s?.Itemstack?.Block is BlockMicroBlock && (!needTake || s.CanTake())
                    && ChiselSignature.TryFromStackTurned(capi, s.Itemstack, out ChiselShape[] turned) && !shapeIndex.ContainsKey(turned[q]))
                {
                    shapeIndex[turned[q]] = (s, q);
                }
            }
        }
        return shapeIndex;

        void AddAll(IInventory i)
        {
            if (i == null)
            {
                return;
            }
            foreach (ItemSlot s in i)
            {
                slots.Add((s, true));
            }
        }
    }

    /// <summary>Quarter turns a ready block of this shape needs once placed; -1 when the player has none.</summary>
    private int TurnsFor(ChiselShape want)
    {
        return ShapeIndex().TryGetValue(want, out var hit) ? hit.Turns : -1;
    }

    /// <summary>
    /// A turned ready block stands at the position: checks how it faces now and sends the next quarter turn
    /// (chisel, rotate mode) until it fits the model. True when a packet was sent; finished when the position is done.
    /// </summary>
    private bool TickTurn(Pending p, long nowMs, ref float budget, out bool finished)
    {
        finished = false;
        BuildEntry e = p.Entry;
        if (!(capi.World.BlockAccessor.GetBlockEntity(e.Pos) is BlockEntityMicroBlock be))
        {
            return false;   // block entity not there yet
        }
        bool have = ChiselSignature.TryFromBlockEntity(capi, be, out ChiselShape now);
        if (have && now.Equals(e.Shape))
        {
            MarkDone(p, placed: true);
            finished = true;
            return false;
        }
        long timeout = capi.IsSinglePlayer ? 1500L : 3000L;
        if (p.TurnsSent > 0 && (!have || now.Equals(p.TurnSeen)) && nowMs - Math.Max(p.TurnSentMs, lastLagMs) < timeout)
        {
            return false;   // waiting for the server to turn it
        }
        if (p.TurnsSent >= MaxTurns)
        {
            // Never fit: it stays as an ordinary placed block, the chisel phase fixes it.
            p.UsedShape = false;
            MarkDone(p, placed: true);
            finished = true;
            return false;
        }
        if (budget < 1f || !InReach(e.Pos, ServerReach.ChiselSlack))
        {
            return false;
        }
        if (!EnsureRotateChisel(e.Pos))
        {
            p.UsedShape = false;
            MarkDone(p, placed: true);
            finished = true;
            return false;
        }
        SendRotate(e.Pos);
        p.TurnsSent++;
        p.TurnSentMs = nowMs;
        p.TurnSeen = have ? now : default;
        budget -= 1f;
        return true;
    }

    /// <summary>Chisel in hand, in its rotate mode (the mode it had is remembered and restored at the end).</summary>
    private bool EnsureRotateChisel(BlockPos pos)
    {
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return false;
        }
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            ItemStack st = hotbar[i]?.Itemstack;
            if (st?.Collectible is ItemChisel)
            {
                inv.ActiveHotbarSlotNumber = i;
                int mode = st.Attributes?.GetInt("toolMode", 0) ?? 0;
                if (chiselModeBefore < 0)
                {
                    chiselModeBefore = mode;
                }
                if (mode != RotateToolMode)
                {
                    SetToolMode(RotateToolMode, pos);
                }
                return true;
            }
        }
        return false;
    }

    /// <summary>Sets the tool mode of the item in hand, here and on the server (same packet the chisel phase uses).</summary>
    private void SetToolMode(int mode, BlockPos pos)
    {
        ItemSlot slot = capi.World.Player.InventoryManager?.ActiveHotbarSlot;
        CollectibleObject coll = slot?.Itemstack?.Collectible;
        // With a block on the cursor the server would add it as a material, and throw where no chisel block stands.
        if (coll == null || capi.World.Player.InventoryManager.MouseItemSlot?.Itemstack?.Block != null)
        {
            return;
        }
        BlockSelection sel = new BlockSelection(pos, BlockFacing.NORTH, capi.World.BlockAccessor.GetBlock(pos));
        try
        {
            coll.SetToolMode(slot, capi.World.Player, sel, mode);
        }
        catch
        {
        }
        Packet_Client packet = new Packet_Client
        {
            Id = 27,
            ToolMode = new Packet_ToolMode { Mode = mode, X = pos.X, Y = pos.Y, Z = pos.Z }
        };
        capi.Network.SendPacketClient(packet);
        slot.MarkDirty();
    }

    /// <summary>One quarter turn of the chisel block (rotate mode, "break" click = +90°).</summary>
    private void SendRotate(BlockPos pos)
    {
        byte[] data;
        using (System.IO.MemoryStream ms = new System.IO.MemoryStream())
        {
            System.IO.BinaryWriter w = new System.IO.BinaryWriter(ms);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(true);
            w.Write((short)BlockFacing.UP.Index);
            w.Write((byte)0);
            data = ms.ToArray();
        }
        capi.Network.SendBlockEntityPacket(pos, 1010, data);
    }

    /// <summary>Gives the chisel back the tool mode it had before the builder turned blocks with it.</summary>
    private void RestoreChiselMode()
    {
        if (chiselModeBefore < 0)
        {
            return;
        }
        int mode = chiselModeBefore;
        chiselModeBefore = -1;
        try
        {
            ItemSlot hand = capi.World.Player.InventoryManager?.ActiveHotbarSlot;
            if (hand?.Itemstack?.Collectible is ItemChisel && hand.Itemstack.Attributes?.GetInt("toolMode", 0) != mode)
            {
                SetToolMode(mode, capi.World.Player.Entity.Pos.AsBlockPos);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// A ready chisel block of this shape is put in hand (from the hotbar or another inventory); its block for
    /// the place packet. turns: quarter turns it needs once placed (0 = fits as it is).
    /// </summary>
    private bool TryShapeInHand(ChiselShape want, out Block block, out int turns)
    {
        block = null;
        turns = 0;
        ItemSlot source = null;
        for (int attempt = 0; attempt < 2 && source == null; attempt++)
        {
            Dictionary<ChiselShape, (ItemSlot Slot, int Turns)> index = ShapeIndex();
            if (index.Count == 0 || !index.TryGetValue(want, out var hit))
            {
                return false;
            }
            ItemSlot s = hit.Slot;
            if (ChiselSignature.TryFromStackTurned(capi, s.Itemstack, out ChiselShape[] now) && now[hit.Turns].Equals(want))
            {
                source = s;
                turns = hit.Turns;
            }
            else
            {
                // Used up (the stack in hand ran out) or changed since the index was built: look again.
                shapeIndex = null;
            }
        }
        if (source == null)
        {
            return false;
        }
        ChiselShape asItIs = ChiselSignature.TryFromStack(capi, source.Itemstack, out ChiselShape s0) ? s0 : default;
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv.GetOwnInventory("hotbar");
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            if (hotbar[i] == source)
            {
                inv.ActiveHotbarSlotNumber = i;
                block = source.Itemstack.Block;
                return true;
            }
        }
        int slot = BuilderSlot();
        if (slot < 0 || !(hotbar is InventoryBase hotbarInv))
        {
            return false;
        }
        object packet = hotbarInv.TryFlipItems(slot, source);
        if (packet != null)
        {
            capi.Network.SendPacketClient(packet);
        }
        shapeIndex = null;   // slots moved
        ItemStack inHand = hotbar[slot]?.Itemstack;
        if (!ChiselSignature.TryFromStack(capi, inHand, out ChiselShape got) || !got.Equals(asItIs))
        {
            return false;
        }
        inv.ActiveHotbarSlotNumber = slot;
        block = inHand.Block;
        return true;
    }

    private Block chiselBlock;

    /// <summary>game:chiseledblock (null when the game has none).</summary>
    private Block ChiselBlock
    {
        get
        {
            if (chiselBlock == null)
            {
                Block b = capi.World.GetBlock(new AssetLocation("chiseledblock"));
                chiselBlock = (b != null && b.Id != 0) ? b : null;
            }
            return chiselBlock;
        }
    }

    /// <summary>
    /// The stack is a whole, untouched chisel block of exactly this material; <paramref name="mixed"/>: any
    /// chisel block that holds this material (cut, or of several materials) — the chisel phase cuts it to the model.
    /// </summary>
    private bool IsFullChiselOf(ItemStack stack, Block material, bool mixed = false)
    {
        if (!(stack?.Block is BlockMicroBlock) || stack.StackSize <= 0)
        {
            return false;
        }
        if (mixed)
        {
            // Placing needs no quota: any material listed in the item counts.
            string[] codes = BlockColorPicker.GetAllMaterialCodesFromItemStack(capi, stack);
            if (codes == null)
            {
                return false;
            }
            foreach (string code in codes)
            {
                if (!string.IsNullOrEmpty(code) && SameMaterial(capi.World.GetBlock(new AssetLocation(code)), material))
                {
                    return true;
                }
            }
            return false;
        }
        if (!BlockColorPicker.TryGetHomogeneousChiselMaterial(capi, stack.Block, stack, out AssetLocation mat))
        {
            return false;
        }
        return SameMaterial(capi.World.GetBlock(mat), material);
    }

    /// <summary>Only the very turn asked for counts in <see cref="SameMaterial"/> (first look, before any turn will do).</summary>
    private bool exactTurnOnly;

    /// <summary>
    /// Exact turn off, a whole block is wanted: the ready chisel block found for it is turned another way, while the
    /// player carries a plain block (turned when placed) or a whole chisel block in the right turn. Those go first.
    /// </summary>
    private bool RightTurnCarriedInstead(BuildEntry e)
    {
        if (IsCreative || ModSettings.Instance.ExactMaterialTurn || !HasOrientation(e.Block) || !ShapeIndex().TryGetValue(e.Shape, out var hit)
            || !IsFullChiselOf(hit.Slot?.Itemstack, e.Block))
        {
            return false;
        }
        IInventory hotbar = capi.World.Player.InventoryManager?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return false;
        }
        exactTurnOnly = true;
        try
        {
            if (IsFullChiselOf(hit.Slot.Itemstack, e.Block))
            {
                return false;   // it is the right one
            }
            bool Right(ItemStack s) => Matches(s, e.Block) || IsFullChiselOf(s, e.Block);
            for (int i = 0; i < Math.Min(hotbar.Count, 10); i++)
            {
                if (Right(hotbar[i]?.Itemstack))
                {
                    return true;
                }
            }
            return FindInInventories(Right, hotbar) != null;
        }
        finally
        {
            exactTurnOnly = false;
        }
    }

    private bool SameMaterial(Block b, Block material)
    {
        if (b == null || b.Id == 0)
        {
            return false;
        }
        if (b.Id == material.Id)
        {
            return true;
        }
        // A plain log is turned by the server when it is placed, a chisel block of it keeps its turn for good: the wrong
        // one would spoil the pattern and the chisel phase would ask for the right material on top of it.
        if (exactTurnOnly || IsCreative || ModSettings.Instance.ExactMaterialTurn)
        {
            return false;
        }
        // Oriented materials (logs…): any turn of the same block.
        return (HasOrientation(material) && FamilyKey(b) == FamilyKey(material));
    }

    /// <summary>
    /// Survival: a whole, untouched chisel block of this material is put in hand (hotbar first, then the
    /// backpack and other own inventories); its block for the place packet, null when the player has none.
    /// With the "cut and mixed chisel blocks" setting, any chisel block holding the material is the last resort.
    /// </summary>
    private Block FullChiselInHand(Block material)
    {
        // Exact turn off: any turn will do, the right one still goes first.
        if (!IsCreative && !ModSettings.Instance.ExactMaterialTurn && HasOrientation(material))
        {
            exactTurnOnly = true;
            try
            {
                Block right = FullChiselInHand(material, mixed: false);
                if (right != null)
                {
                    return right;
                }
            }
            finally
            {
                exactTurnOnly = false;
            }
        }
        return FullChiselInHand(material, mixed: false)
            ?? (ModSettings.Instance.UseMixedChiselBlocks ? FullChiselInHand(material, mixed: true) : null);
    }

    private Block FullChiselInHand(Block material, bool mixed)
    {
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        if (hotbar == null)
        {
            return null;
        }
        if (IsFullChiselOf(inv.ActiveHotbarSlot?.Itemstack, material, mixed))
        {
            return inv.ActiveHotbarSlot.Itemstack.Block;
        }
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            if (IsFullChiselOf(hotbar[i]?.Itemstack, material, mixed))
            {
                inv.ActiveHotbarSlotNumber = i;
                return hotbar[i].Itemstack.Block;
            }
        }
        ItemSlot source = FindInInventories(s => IsFullChiselOf(s, material, mixed), hotbar);
        int slot = BuilderSlot();
        if (source == null || slot < 0 || !(hotbar is InventoryBase hotbarInv))
        {
            return null;
        }
        object packet = hotbarInv.TryFlipItems(slot, source);
        if (packet != null)
        {
            capi.Network.SendPacketClient(packet);
        }
        shapeIndex = null;   // slots moved
        if (!IsFullChiselOf(hotbar[slot]?.Itemstack, material, mixed))
        {
            return null;
        }
        inv.ActiveHotbarSlotNumber = slot;
        return hotbar[slot].Itemstack.Block;
    }

    /// <summary>
    /// Creative: a whole chisel block of the material in hand (the same item the game gives when picking a
    /// chiselled block: its block entity data without the position).
    /// </summary>
    private bool EnsureChiselInHand(Block material)
    {
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory hotbar = inv?.GetOwnInventory("hotbar");
        if (hotbar == null || ChiselBlock == null)
        {
            return false;
        }
        if (IsFullChiselOf(inv.ActiveHotbarSlot?.Itemstack, material))
        {
            return true;
        }
        int count = Math.Min(hotbar.Count, 10);
        for (int i = 0; i < count; i++)
        {
            if (IsFullChiselOf(hotbar[i]?.Itemstack, material))
            {
                inv.ActiveHotbarSlotNumber = i;
                return true;
            }
        }
        int slot = BuilderSlot();
        if (slot < 0 || !(hotbar is InventoryBase hb))
        {
            return false;
        }
        ItemStack stack = new ItemStack(ChiselBlock, Math.Max(1, ChiselBlock.MaxStackSize));
        ITreeAttribute tree = stack.Attributes;
        tree["materials"] = new StringArrayAttribute(new string[1] { material.Code.ToString() });
        tree["cuboids"] = new IntArrayAttribute(new int[1] { unchecked((int)BlockColorPicker.FullUnmodifiedCuboid) });
        tree.SetInt("rotation", 360 << 10);
        tree.SetInt("decorRot", 0);
        tree.SetString("blockName", "");
        // Side solidity is left out: the server works it out from the cuboids when it is missing.
        hb[slot].Itemstack = stack;
        hb[slot].MarkDirty();
        SendCreativeStack(hb, slot, stack);
        inv.ActiveHotbarSlotNumber = slot;
        return true;
    }

    private ItemSlot FindInInventories(Block want, IInventory hotbar)
    {
        return FindInInventories(s => Matches(s, want), hotbar);
    }

    private ItemSlot FindInInventories(System.Func<ItemStack, bool> match, IInventory hotbar)
    {
        IPlayerInventoryManager inv = capi.World.Player.InventoryManager;
        IInventory backpack = inv.GetOwnInventory("backpack");
        ItemSlot found = Scan(backpack);
        if (found != null)
        {
            return found;
        }
        foreach (KeyValuePair<string, IInventory> kv in inv.Inventories)
        {
            if (kv.Value == null || kv.Value == hotbar || kv.Value == backpack || (kv.Key != null && (kv.Key.Contains("creative") || kv.Key.Contains("mouse") || kv.Key.Contains("craftinggrid"))))
            {
                continue;
            }
            found = Scan(kv.Value);
            if (found != null)
            {
                return found;
            }
        }
        return null;
        ItemSlot Scan(IInventory i)
        {
            if (i == null)
            {
                return null;
            }
            foreach (ItemSlot s in i)
            {
                if (s != null && match(s.Itemstack) && s.CanTake())
                {
                    return s;
                }
            }
            return null;
        }
    }

    private void SendCreativeStack(InventoryBase inv, int slotId, ItemStack stack)
    {
        try
        {
            Packet_Client packet = new Packet_Client
            {
                Id = 10,
                CreateItemstack = new Packet_CreateItemstack
                {
                    Itemstack = StackConverter.ToPacket(stack),
                    TargetInventoryId = inv.InventoryID,
                    TargetSlot = slotId,
                    TargetLastChanged = inv.lastChangedSinceServerStart
                }
            };
            capi.Network.SendPacketClient(packet);
        }
        catch
        {
        }
    }

    private void SelectChiselSlot()
    {
        try
        {
            IInventory hotbar = capi.World.Player.InventoryManager?.GetOwnInventory("hotbar");
            if (hotbar == null)
            {
                return;
            }
            for (int i = 0; i < Math.Min(hotbar.Count, 10); i++)
            {
                if (hotbar[i]?.Itemstack?.Collectible is ItemChisel)
                {
                    capi.World.Player.InventoryManager.ActiveHotbarSlotNumber = i;
                    return;
                }
            }
        }
        catch
        {
        }
    }

    private string SafeName(Block b)
    {
        try
        {
            return new ItemStack(b).GetName() ?? b.Code.ToString();
        }
        catch
        {
            return b?.Code?.ToString() ?? "?";
        }
    }

    // ---------------------------------------------------------------- place packet

    /// <summary>
    /// Face and hit point per facing letter: the held block picks its orientation from them on the
    /// server (same table Schematica uses for oriented blocks). The hit points are far outside the block on purpose
    /// (the server reads long / 1024, so these are tens of thousands of blocks away): Block.SuggestedHVOrientation
    /// faces the block along the line from the player's eyes to the hit point, and a point that far makes the facing
    /// the same wherever the player stands. Not to be scaled to HitCenter.
    /// </summary>
    private static readonly Dictionary<char, (int face, long hitX, long hitY, long hitZ)> DirByLetter = new Dictionary<char, (int, long, long, long)>
    {
        { 'n', (BlockFacing.DOWN.Index, -25_000_000L, 50_000_000L, -100_000_000L) },
        { 's', (BlockFacing.DOWN.Index, 25_000_000L, 50_000_000L, 50_000_000L) },
        { 'e', (BlockFacing.DOWN.Index, 100_000_000L, 50_000_000L, 50_000_000L) },
        { 'w', (BlockFacing.DOWN.Index, -100_000_000L, 50_000_000L, 50_000_000L) },
        { 'u', (BlockFacing.WEST.Index, 50_000_000L, 50_000_000L, 50_000_000L) },
        { 'd', (BlockFacing.WEST.Index, 50_000_000L, 50_000_000L, 50_000_000L) }
    };

    private static readonly Dictionary<string, char> DirWords = new Dictionary<string, char>(StringComparer.OrdinalIgnoreCase)
    {
        { "north", 'n' }, { "south", 's' }, { "east", 'e' }, { "west", 'w' }, { "up", 'u' }, { "down", 'd' },
        { "n", 'n' }, { "s", 's' }, { "e", 'e' }, { "w", 'w' }, { "u", 'u' }, { "d", 'd' },
        { "ns", 's' }, { "we", 'e' }, { "ew", 'w' }, { "sn", 'n' }, { "ud", 'd' }, { "du", 'u' }
    };

    private static readonly System.Reflection.FieldInfo PillarInverted = typeof(BlockBehaviorPillar).GetField("invertedPlacement", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

    /// <summary>
    /// Pillar blocks (planks, logs: "-ns" / "-we" / "-ud") take their axis from the clicked face, not from
    /// the player's look: north face → ns, east → we, top → ud.
    /// </summary>
    private static bool TryPillarFace(Block block, out int face)
    {
        face = -1;
        BlockBehaviorPillar pillar = block.GetBehavior<BlockBehaviorPillar>();
        if (pillar == null)
        {
            return false;
        }
        string axis = block.LastCodePart();
        bool inverted = false;
        try
        {
            inverted = PillarInverted != null && (bool)PillarInverted.GetValue(pillar);
        }
        catch
        {
        }
        if (inverted)
        {
            // Inverted pillars: a side face gives "ud"; the other two follow the look direction.
            face = (axis == "ud") ? BlockFacing.NORTH.Index : BlockFacing.UP.Index;
            return true;
        }
        switch (axis)
        {
            case "ns":
                face = BlockFacing.NORTH.Index;
                return true;
            case "we":
                face = BlockFacing.EAST.Index;
                return true;
            case "ud":
                face = BlockFacing.UP.Index;
                return true;
        }
        return false;
    }

    /// <summary>The middle of a face in a BlockPlaceOrBreak packet: the server reads hit positions as long / 1024 (CollectibleNet.DeserializeDouble).</summary>
    internal const long HitCenter = 512L;

    private static (int face, long hitX, long hitY, long hitZ) Orientation(Block block)
    {
        (int, long, long, long) result = (BlockFacing.UP.Index, HitCenter, HitCenter, HitCenter);
        if (TryPillarFace(block, out int pillarFace))
        {
            return (pillarFace, HitCenter, HitCenter, HitCenter);
        }
        // Slabs that face any side (glass slabs…): a click in the middle of a face gives the turn opposite that face.
        if (block.Variant != null && block.Variant.TryGetValue("rot", out string rot) && BuildPlanner.HasBehaviorNamed(block, "BlockBehaviorOmniRotatable"))
        {
            BlockFacing want = BlockFacing.FromCode(rot);
            if (want != null)
            {
                return (want.Opposite.Index, HitCenter, HitCenter, HitCenter);
            }
        }
        string dir = null;
        if (block.Variant != null)
        {
            foreach (string key in new string[7] { "side", "facing", "horizontalorientation", "orientation", "axis", "rotation", "type" })
            {
                if (block.Variant.TryGetValue(key, out string v) && v != null && DirWords.ContainsKey(v))
                {
                    dir = v;
                    break;
                }
            }
        }
        if (dir == null)
        {
            foreach (string part in block.Code.Path.Split('-'))
            {
                if (part.Length > 1 && DirWords.ContainsKey(part))
                {
                    dir = part;
                    break;
                }
            }
        }
        if (dir != null && DirWords.TryGetValue(dir, out char c) && DirByLetter.TryGetValue(c, out var o))
        {
            result = o;
        }
        // Stairs and other up/down blocks take up or down from the clicked face when it is the top or the bottom one.
        if (block.Variant != null && block.Variant.TryGetValue("verticalorientation", out string vert) && (vert == "up" || vert == "down"))
        {
            result.Item1 = (vert == "up") ? BlockFacing.UP.Index : BlockFacing.DOWN.Index;
        }
        return result;
    }

    private void SendPlace(BlockPos pos, Block block)
    {
        var (face, hx, hy, hz) = Orientation(block);
        Packet_ClientBlockPlaceOrBreak packet = new Packet_ClientBlockPlaceOrBreak
        {
            X = pos.X,
            Y = pos.Y,
            Z = pos.Z,
            Mode = 1,
            BlockType = block.Id,
            OnBlockFace = face,
            HitX = hx,
            HitY = hy,
            HitZ = hz,
            SelectionBoxIndex = 0,
            DidOffset = 0
        };
        Packet_Client client = new Packet_Client
        {
            Id = Packet_ClientIdEnum.BlockPlaceOrBreak
        };
        client.SetBlockPlaceOrBreak(packet);
        capi.Network.SendPacketClient(client);
    }

    // ---------------------------------------------------------------- HUD events

    private void SetReach(bool blocked)
    {
        if (reachBlocked != blocked)
        {
            reachBlocked = blocked;
            OnReachStateChanged?.Invoke(blocked);
        }
    }

    private void SetMissing(string name)
    {
        if (missingReported != name)
        {
            missingReported = name;
            OnMaterialMissingChanged?.Invoke(name);
        }
    }

    private void SetLag(int ms)
    {
        if ((ms == 0) == (lastLagReported == 0) && Math.Abs(ms - lastLagReported) < 100)
        {
            return;
        }
        lastLagReported = ms;
        OnServerLagChanged?.Invoke(ms);
    }
}
