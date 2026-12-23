using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

public class ChiselConveyor
{
    private ICoreClientAPI capi;

    private VoxelsStorage myVox;

    private List<ChiselOperation> operationQueue;

    private List<ChiselOperation> deferredOps;

    private List<BlockPos> blocksToBreak;

    private int currentIndex = 0;

    private int breakIndex = 0;

    private bool isBreakingPhase = true;

    private int skippedAirBlocks = 0;

    private long tickerID;

    private bool activeChiseling = false;

    private long settleCallbackId = 0L;

    private bool paused = false;

    private int lastReportedProgress = -1;

    private BlockPos lastChiseledBlock = null;

    private long lastSentMs = 0L;

    private const long SERVER_LAG_THRESHOLD_MS = 500L;

    private bool reachBlocked = false;

    private const float REACH_TOLERANCE = 0.5f;

    private bool chiselMissing = false;

    private bool hammerMissing = false;

    private string lastMissingMaterialName = null;

    private string lastWrongSideMessage = null;

    /// <summary>The turned material the run is waiting for (survival, exact turns).</summary>
    private AssetLocation neededTurn;

    private bool turnHintShown;

    private bool mouseBusy = false;

    private float opsPerSecond = 40f;

    // Chisel packets we may send right now: grows by opsPerSecond * dt each tick.
    private float opsBudget;

    private IReadOnlyDictionary<BlockPos, VoxelBlockData> goalBlocksCache;

    private readonly HashSet<BlockPos> touchedBlocks = new HashSet<BlockPos>();

    private HashSet<BlockPos> verifyScope;

    private HashSet<BlockPos> confirmedChiselBlocks = new HashSet<BlockPos>();

    /// <summary>
    /// Rock and ore blocks that would break off during the run (see <see cref="FloatingSupport"/>): made chisel
    /// blocks first, before any break or chisel stroke, with temporary support blocks where needed.
    /// </summary>
    private RockGuard rockGuard;

    private int lastToolMode = -1;

    private ChiselRepair chiselRepair;

    private HashSet<BlockPos> overlayCarvedBlocks = new HashSet<BlockPos>();

    private bool overlayClassificationPrimed = false;

    private Dictionary<byte, byte> paletteToMaterialIdx = new Dictionary<byte, byte>();

    private Dictionary<BlockPos, Dictionary<byte, byte>> blockPaletteToMatIdx = new Dictionary<BlockPos, Dictionary<byte, byte>>();

    private HashSet<BlockPos> materialsInitialized = new HashSet<BlockPos>();

    /// <summary>Slabs and stairs whose own material needs more quota than the block brings: how much, by position.</summary>
    private readonly Dictionary<BlockPos, int> baseQuotaNeeded = new Dictionary<BlockPos, int>();

    /// <summary>
    /// Survival: slabs and stairs that needed a second item of their material while the player only carries it turned
    /// another way (they always drop in one turn). The corrective pass fills the voxels still missing with the
    /// carried turn: Slot is where it is in the block, For the slot it stands in for.
    /// </summary>
    private readonly Dictionary<BlockPos, (byte Slot, byte For)> standInSlots = new Dictionary<BlockPos, (byte, byte)>();

    private readonly Dictionary<BlockPos, long> materialsSentMs = new Dictionary<BlockPos, long>();

    private readonly Dictionary<BlockPos, long> beWaitSinceMs = new Dictionary<BlockPos, long>();

    private long sessionStartTimeMs = 0L;

    private int sessionStartOps = 0;

    private int lastSavedOps = 0;

    private MaterialMapping carveMonoMapping;

    private int verificationAttempts = 0;

    private const int MAX_VERIFY_PASSES = 8;

    private int lastVerifyGapCount = int.MaxValue;

    private int settlePolls;

    // After the last op is sent: waiting for the server to catch up, then comparing the world with the model.
    private bool verifying;

    private int lastSettleGap;

    private int settleNoDropStreak;

    private const int SETTLE_PLATEAU_LIMIT = 3;

    private const int MAX_SETTLE_POLLS = 1200;

    private const int REBUILD_MIN_GOAL_VOXELS = 3072;

    private readonly HashSet<BlockPos> needsMaterialReinit = new HashSet<BlockPos>();

    private static readonly string[] OrientationVariantGroups = new string[5] { "horizontalorientation", "side", "orientation", "rotation", "verticalorientation" };

    public bool ReachBlocked => reachBlocked;

    public int TotalOperations => (blocksToBreak?.Count ?? 0) + (operationQueue?.Count ?? 0);

    public int CompletedOperations => breakIndex + ((!isBreakingPhase) ? currentIndex : 0);

    /// <summary>Progress of the current phase: breaking (blocks) or chiselling (operations).</summary>
    public float ProgressPercent
    {
        get
        {
            if (verifying)
            {
                return (scanTotal > 0) ? Math.Min(100f, Volatile.Read(ref scanDone) * 100f / scanTotal) : 100f;
            }
            if (isBreakingPhase)
            {
                int n = blocksToBreak?.Count ?? 0;
                return (n > 0) ? ((float)breakIndex / (float)n * 100f) : 0f;
            }
            int m = operationQueue?.Count ?? 0;
            return (m > 0) ? ((float)currentIndex / (float)m * 100f) : 0f;
        }
    }

    /// <summary>Text for the progress bar: "Breaking 1 200 / 35 000" or "Chiselling 40%".</summary>
    public string ProgressLabel
    {
        get
        {
            if (verifying)
            {
                return (scanTotal > 0) ? $"{Lang.T("Checking")} {(int)ProgressPercent}%" : Lang.T("Checking");
            }
            if (isBreakingPhase)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0} {1:N0} / {2:N0}", Lang.T("Breaking"), breakIndex, blocksToBreak?.Count ?? 0).Replace(',', ' ');
            }
            if (verificationAttempts > 0)
            {
                return $"{string.Format(Lang.T("Fixing, pass {0}"), verificationAttempts)}: {(int)ProgressPercent}%";
            }
            return $"{Lang.T("Chiselling")} {(int)ProgressPercent}%";
        }
    }

    // ---- breaking
    private float breakPerSecond = 40f;

    // Blocks we may send right now: grows by breakPerSecond * dt each tick, so the rate does not depend on tick length.
    private float breakBudget;

    // Last time the server delay was over the limit; pending breaks wait at least the timeout after it.
    private long lastLagMs;

    private int lastLagReported;

    // Blocks left alone: the held tool's tier is too low, or the land is claimed.
    private int breakSkipped;

    /// <summary>Server delay in ms while breaking is paused for it; 0 when it runs again.</summary>
    public event Action<int> OnServerLagChanged;

    private const int BREAK_MAX_ATTEMPTS = 3;

    // Sent break packets waiting for the server's answer: the block must turn into air.
    private readonly Queue<(BlockPos Pos, long SentMs, int Attempt)> pendingBreaks = new Queue<(BlockPos, long, int)>();

    // Too hard blocks a conversion to a chisel block was sent for: broken once the chisel block is there.
    private readonly Queue<(BlockPos Pos, long SentMs)> pendingChiselBreaks = new Queue<(BlockPos, long)>();

    // Too hard blocks that were made chisel blocks and broken (reported at the end of the phase).
    private int breakChiselled;

    private int breakFirstChecked;

    private int breakFirstOk;

    private int breakFailed;

    private long phaseStartMs;

    private int phaseStartDone;

    private long lastReportMs;

    public bool IsActive => activeChiseling;

    public string ModelName => myVox?.GetFileName() ?? "";

    public int SkippedAirBlocks => skippedAirBlocks;

    public bool PreserveSurroundings { get; set; } = false;

    public bool AdditiveOverlay { get; set; } = false;

    /// <summary>
    /// Mapping to chisel with instead of the model's own one: the model's mapping with the material rules
    /// applied (replacements, switched-off materials) and blocks the chisel can't take left out.
    /// </summary>
    public MaterialMapping MappingOverride { get; set; }

    /// <summary>Model positions the conveyor leaves alone (blocks the builder placed that can't be chiselled).</summary>
    public HashSet<BlockPos> SkipPositions { get; set; }

    /// <summary>For the progress file: the builder finished before this run, and the ready chisel blocks it placed.</summary>
    public bool Built { get; set; }

    public HashSet<BlockPos> ReadyPlaced { get; set; }

    private MaterialMapping BaseMapping => MappingOverride ?? myVox?.MaterialMapping;

    private MaterialMapping ActiveMapping => carveMonoMapping ?? BaseMapping;

    /// <summary>
    /// Shared build: only these positions are broken and chiselled here (other players do the rest); null = all.
    /// </summary>
    public ShareRegion? Part { get; set; }

    /// <summary>Blocks are chiselled from the top layer down instead of from the bottom up.</summary>
    public bool TopDown { get; set; }

    private int LayerOrder(BlockPos pos) => TopDown ? -pos.Y : pos.Y;

    private bool InPart(BlockPos pos)
    {
        ShareRegion? part = Part;
        return !part.HasValue || part.Value.Contains(pos);
    }

    private bool SkipPositionsContains(BlockPos pos)
    {
        HashSet<BlockPos> skip = SkipPositions;
        return (skip != null && skip.Contains(pos)) || !InPart(pos);
    }

    /// <summary>The model's blocks without <see cref="SkipPositions"/> and outside <see cref="Part"/>.</summary>
    private IReadOnlyDictionary<BlockPos, VoxelBlockData> GoalBlocks()
    {
        IReadOnlyDictionary<BlockPos, VoxelBlockData> all = myVox.GetVoxelBlocksReadOnly();
        HashSet<BlockPos> skip = SkipPositions;
        if ((skip == null || skip.Count == 0) && !Part.HasValue)
        {
            return all;
        }
        Dictionary<BlockPos, VoxelBlockData> kept = new Dictionary<BlockPos, VoxelBlockData>(all.Count);
        foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in all)
        {
            if (!SkipPositionsContains(kv.Key))
            {
                kept[kv.Key] = kv.Value;
            }
        }
        return kept;
    }

    public event Action<bool> OnReachStateChanged;

    public event Action<bool> OnChiselMissingChanged;

    public event Action<bool> OnHammerMissingChanged;

    public event Action<string> OnMaterialMissingChanged;

    public event Action<string> OnMaterialWrongSideChanged;

    public event Action<bool> OnMouseBusyChanged;

    public event Action<float> OnProgressChanged;

    public event Action OnCompleted;

    /// <summary>
    /// Only the break phase runs (before the builder): no chisel operations are planned, and when the last
    /// extra block is gone <see cref="OnBreakingDone"/> fires instead of chiselling and verification.
    /// </summary>
    public bool BreakOnly;

    /// <summary>
    /// Model positions to break as well (before the builder): blocks of another material standing where
    /// the builder has to place one.
    /// </summary>
    public List<BlockPos> AlsoBreak;

    public event Action OnBreakingDone;

    public event Action<int, int> OnVerificationStatusChanged;

    private void SetMouseBusy(bool busy)
    {
        if (mouseBusy != busy)
        {
            mouseBusy = busy;
            this.OnMouseBusyChanged?.Invoke(busy);
        }
    }

    private void ApplySpeedSettings()
    {
        RefreshSpeedSettings();
        opsBudget = 0f;
        breakBudget = 0f;
    }

    /// <summary>Reads the speeds from the settings; called every tick, so a change in the browser applies at once.</summary>
    private void RefreshSpeedSettings()
    {
        ModSettings instance = ModSettings.Instance;
        bool isSinglePlayer = capi.IsSinglePlayer;
        float ops = instance.ChiselRate(isSinglePlayer);
        float brk = instance.BreakRate(isSinglePlayer);
        bool changed = ops != opsPerSecond || brk != breakPerSecond;
        opsPerSecond = ops;
        breakPerSecond = brk;
        if (changed && activeChiseling)
        {
            // The time estimate measured at the old speed is meaningless now: measure again from here.
            StartPhaseClock();
        }
    }

    public ChiselConveyor(ICoreClientAPI clientApi, VoxelsStorage storage)
    {
        capi = clientApi;
        myVox = storage;
        chiselRepair = new ChiselRepair(clientApi);
    }

    public static float EstimateOpsPerSec(ICoreClientAPI capi)
    {
        return ModSettings.Instance.ChiselRate(capi.IsSinglePlayer);
    }

    public static int EstimateSeconds(ICoreClientAPI capi, int ops)
    {
        if (ops <= 0)
        {
            return 0;
        }
        float num = EstimateOpsPerSec(capi);
        return (int)Math.Ceiling((float)ops / num);
    }

    public int GetEstimatedRemainingSeconds()
    {
        if (verifying && activeChiseling)
        {
            // While a scan runs: time left from how fast blocks are being compared.
            int sDone = Volatile.Read(ref scanDone);
            long sMs = capi.ElapsedMilliseconds - scanStartedMs;
            if (scanTotal <= 0 || sDone < 50 || sMs < 1000)
            {
                return -1;
            }
            return (int)((double)sMs / sDone * (scanTotal - sDone) / 1000.0);
        }
        if (!activeChiseling || TotalOperations == 0)
        {
            return -1;
        }
        // Breaking and chiselling run at different rates, so each phase gets its own estimate.
        int done = isBreakingPhase ? breakIndex : currentIndex;
        int total = isBreakingPhase ? (blocksToBreak?.Count ?? 0) : (operationQueue?.Count ?? 0);
        int num4 = total - done;
        // Never faster than the speed setting; it is also the estimate until there is enough to measure.
        double bySetting = num4 / (double)Math.Max(1f, isBreakingPhase ? breakPerSecond : opsPerSecond);
        int num = done - phaseStartDone;
        long num2 = capi.ElapsedMilliseconds - phaseStartMs;
        if (num < 20 || num2 < 2000)
        {
            return (int)bySetting;
        }
        double measured = (double)num2 / (double)num * (double)num4 / 1000.0;
        return (int)Math.Max(measured, bySetting);
    }

    public static int CountChiselOperations(VoxelsStorage storage)
    {
        return CountChiselOperations(storage, storage.MaterialMapping);
    }

    /// <summary>
    /// Counts operations for <paramref name="mapping"/> without touching the storage's own mapping,
    /// so an already loaded (shared) model can be recounted for a new colour assignment.
    /// </summary>
    public static int CountChiselOperations(VoxelsStorage storage, MaterialMapping mapping)
    {
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = storage.GetVoxelBlocksReadOnly();
        byte b = byte.MaxValue;
        HashSet<byte> hashSet = null;
        if (mapping != null && !mapping.IsEmpty)
        {
            hashSet = new HashSet<byte>(mapping.Assignments.Keys);
            while (hashSet.Contains(b) && b > 0)
            {
                b--;
            }
        }
        Dictionary<byte, byte> sameBlockCanon = BuildSameBlockPaletteCanon(mapping);
        byte[][] palette = storage.Palette;
        // The operations of a block depend on its voxels only, and most blocks of a solid model are one of
        // a few shared "full block of one colour" objects: plan every distinct block once.
        Dictionary<VoxelBlockData, int> times = new Dictionary<VoxelBlockData, int>(ReferenceEqualityComparer.Instance);
        if (voxelBlocks is RunBlockMap map)
        {
            for (int i = 0; i < map.EntryData.Length; i++)
            {
                System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(times, map.EntryData[i], out _) += map.EntryLength[i];
            }
        }
        else
        {
            foreach (KeyValuePair<BlockPos, VoxelBlockData> kv in voxelBlocks)
            {
                if (kv.Value != null)
                {
                    System.Runtime.InteropServices.CollectionsMarshal.GetValueRefOrAddDefault(times, kv.Value, out _)++;
                }
            }
        }
        KeyValuePair<VoxelBlockData, int>[] distinct = new List<KeyValuePair<VoxelBlockData, int>>(times).ToArray();
        long total = 0;
        Parallel.For(0, distinct.Length, () => new CountScratch(), delegate (int i, ParallelLoopState _, CountScratch local)
        {
            local.Total += (long)CountBlockOps(distinct[i].Key, local, b, hashSet, palette, sameBlockCanon) * distinct[i].Value;
            return local;
        }, delegate (CountScratch local)
        {
            Interlocked.Add(ref total, local.Total);
        });
        return (int)Math.Min(total, int.MaxValue);
    }

    /// <summary>Buffers of one counting thread: a block is counted without allocating anything.</summary>
    private sealed class CountScratch
    {
        public readonly int[] Target = new int[4096];

        public readonly int[] Init = new int[4096];

        public readonly Dictionary<byte, int> Used = new Dictionary<byte, int>();

        public readonly List<ChiselOperation> Ops = new List<ChiselOperation>();

        public readonly List<ChiselOperation> Deferred = new List<ChiselOperation>();

        public long Total;
    }

    private static readonly System.Func<int, bool> PaintAnything = _ => true;

    private static readonly System.Func<int, int> WholeBlockQuota = _ => 4096;

    /// <summary>How many operations <see cref="ComputeBlockOps"/> gives for a block that is still whole.</summary>
    private static int CountBlockOps(VoxelBlockData goalData, CountScratch s, byte baseIdx, HashSet<byte> mappedIndices, byte[][] palette, Dictionary<byte, byte> sameBlockCanon)
    {
        if (goalData.VoxelCount == 0)
        {
            return 0;
        }
        FillGoalClasses(goalData, baseIdx, mappedIndices, palette, sameBlockCanon, null, s.Target, s.Used);
        Array.Fill(s.Init, BaseClass);
        int strokes = LayeredPlanner.Count(s.Init, s.Target, null, PaintAnything, WholeBlockQuota);
        if (strokes >= 0)
        {
            return strokes;
        }
        Interlocked.Increment(ref LayeredFallbacks);
        s.Ops.Clear();
        s.Deferred.Clear();
        ComputeBlockOpsLegacy(new BlockPos(0, 0, 0, 0), goalData, s.Ops, s.Deferred, baseIdx, mappedIndices, palette, sameBlockCanon);
        return s.Ops.Count + s.Deferred.Count;
    }

    /// <summary>
    /// The count the slow way: every block planned in full, as chiselling does. Kept for the tests, which
    /// check that <see cref="CountChiselOperations(VoxelsStorage, MaterialMapping)"/> gives the same number.
    /// </summary>
    internal static int CountChiselOperationsReference(VoxelsStorage storage, MaterialMapping mapping)
    {
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = storage.GetVoxelBlocksReadOnly();
        byte b = byte.MaxValue;
        HashSet<byte> hashSet = null;
        if (mapping != null && !mapping.IsEmpty)
        {
            hashSet = new HashSet<byte>(mapping.Assignments.Keys);
            while (hashSet.Contains(b) && b > 0)
            {
                b--;
            }
        }
        Dictionary<byte, byte> sameBlockCanon = BuildSameBlockPaletteCanon(mapping);
        byte[][] palette = storage.Palette;
        KeyValuePair<BlockPos, VoxelBlockData>[] blocks = new List<KeyValuePair<BlockPos, VoxelBlockData>>(voxelBlocks).ToArray();
        int total = 0;
        Parallel.For(0, blocks.Length, () => (new List<ChiselOperation>(), new List<ChiselOperation>(), 0), delegate (int i, ParallelLoopState _, (List<ChiselOperation> ops, List<ChiselOperation> deferred, int count) local)
        {
            local.ops.Clear();
            local.deferred.Clear();
            ComputeBlockOps(blocks[i].Key, blocks[i].Value, local.ops, local.deferred, b, hashSet, palette, sameBlockCanon);
            local.count += local.ops.Count + local.deferred.Count;
            return local;
        }, delegate ((List<ChiselOperation> ops, List<ChiselOperation> deferred, int count) local)
        {
            Interlocked.Add(ref total, local.count);
        });
        return total;
    }


    public bool ChisellingActive()
    {
        return activeChiseling;
    }

    public void StartConveyor()
    {
        chiselRepair.Reset();
        verificationAttempts = 0;
        lastVerifyGapCount = int.MaxValue;
        SetupCarveMonoMappingIfNeeded();
        RefreshCarriedExact();
        confirmedChiselBlocks.Clear();
        refusedBlocks.Clear();
        timeoutsInARow = 0;
        pendingConversions.Clear();
        materialsInitialized.Clear();
        materialsSentMs.Clear();
        beWaitSinceMs.Clear();
        needsMaterialReinit.Clear();
        skippedAirBlocks = 0;
        overlayCarvedBlocks.Clear();
        overlayClassificationPrimed = false;
        BuildPaletteToMaterialIdxMap();
        BuildOperationQueue();
        goalBlocksCache = myVox.GetVoxelBlocksReadOnly();
        touchedBlocks.Clear();
        verifyScope = null;
        paused = false;
        activeChiseling = true;
        verifying = false;
        isBreakingPhase = blocksToBreak.Count > 0;
        breakIndex = 0;
        currentIndex = 0;
        lastReportedProgress = -1;
        lastChiseledBlock = null;
        lastSentMs = 0L;
        BuildAnchorQueue(blocksToBreak);
        ApplySpeedSettings();
        lastToolMode = -1;
        sessionStartTimeMs = capi.ElapsedMilliseconds;
        sessionStartOps = 0;
        lastSavedOps = 0;
        ResetBreakTracking();
        if (blocksToBreak.Count == 0 && operationQueue.Count == 0)
        {
            activeChiseling = false;
            return;
        }
        int millisecondInterval = (capi.IsSinglePlayer ? 25 : 100);
        tickerID = capi.World.RegisterGameTickListener(ProcessTick, millisecondInterval);
        SaveProgress();
    }

    private void ResetBreakTracking()
    {
        pendingBreaks.Clear();
        pendingChiselBreaks.Clear();
        breakFirstChecked = 0;
        breakFirstOk = 0;
        breakFailed = 0;
        breakSkipped = 0;
        breakChiselled = 0;
        breakBudget = 0f;
        lastLagMs = 0L;
        SetServerLag(0);
        StartPhaseClock();
    }

    private void StartPhaseClock()
    {
        phaseStartMs = capi.ElapsedMilliseconds;
        phaseStartDone = isBreakingPhase ? breakIndex : currentIndex;
        lastReportMs = 0L;
        lastReportedProgress = -1;
    }

    private void BuildPaletteToMaterialIdxMap()
    {
        paletteToMaterialIdx.Clear();
        blockPaletteToMatIdx.Clear();
        MaterialMapping activeMapping = ActiveMapping;
        if (activeMapping == null || activeMapping.IsEmpty)
        {
            return;
        }
        HashSet<byte> hashSet = new HashSet<byte>();
        foreach (KeyValuePair<byte, string> assignment in activeMapping.Assignments)
        {
            if (activeMapping.TryGet(assignment.Key, out var loc))
            {
                Block block = capi.World.GetBlock(loc);
                if (block != null && block.Id != 0)
                {
                    hashSet.Add(assignment.Key);
                }
            }
        }
        if (hashSet.Count == 0)
        {
            return;
        }
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = myVox.GetVoxelBlocksReadOnly();
        foreach (KeyValuePair<BlockPos, VoxelBlockData> item in voxelBlocks)
        {
            VoxelBlockData value = item.Value;
            Dictionary<byte, int> dictionary = new Dictionary<byte, int>();
            for (int i = 0; i < 16; i++)
            {
                for (int j = 0; j < 16; j++)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        if (!value.Voxels[i, j, k])
                        {
                            continue;
                        }
                        byte b = value.MaterialIndex[i, j, k];
                        if (hashSet.Contains(b))
                        {
                            if (!dictionary.TryGetValue(b, out var value2))
                            {
                                value2 = 0;
                            }
                            dictionary[b] = value2 + 1;
                        }
                    }
                }
            }
            if (dictionary.Count == 0)
            {
                continue;
            }
            List<KeyValuePair<byte, int>> list = new List<KeyValuePair<byte, int>>(dictionary);
            list.Sort(delegate (KeyValuePair<byte, int> a, KeyValuePair<byte, int> keyValuePair)
            {
                int num3 = keyValuePair.Value.CompareTo(a.Value);
                return (num3 != 0) ? num3 : a.Key.CompareTo(keyValuePair.Key);
            });
            Dictionary<byte, byte> dictionary2 = new Dictionary<byte, byte>();
            int num = 1;
            foreach (KeyValuePair<byte, int> item2 in list)
            {
                dictionary2[item2.Key] = (byte)num++;
                if (num >= 255)
                {
                    break;
                }
            }
            blockPaletteToMatIdx[item.Key] = dictionary2;
        }
        if (myVox.UsedPaletteIndices == null)
        {
            return;
        }
        int num2 = 1;
        foreach (byte usedPaletteIndex in myVox.UsedPaletteIndices)
        {
            if (hashSet.Contains(usedPaletteIndex))
            {
                paletteToMaterialIdx[usedPaletteIndex] = (byte)num2++;
                if (num2 >= 255)
                {
                    break;
                }
            }
        }
    }

    public void ResumeFromIndex(int savedIndex)
    {
        verificationAttempts = 0;
        lastVerifyGapCount = int.MaxValue;
        SetupCarveMonoMappingIfNeeded();
        RefreshCarriedExact();
        confirmedChiselBlocks.Clear();
        refusedBlocks.Clear();
        timeoutsInARow = 0;
        pendingConversions.Clear();
        materialsInitialized.Clear();
        materialsSentMs.Clear();
        beWaitSinceMs.Clear();
        needsMaterialReinit.Clear();
        skippedAirBlocks = 0;
        overlayCarvedBlocks.Clear();
        overlayClassificationPrimed = false;
        if (AdditiveOverlay)
        {
            ChiselProgress chiselProgress = LoadProgress(myVox.GetFileName(), ChiselProgress.CurrentWorld);
            if (chiselProgress?.OverlayCarvedBlocks != null)
            {
                overlayClassificationPrimed = true;
                foreach (string overlayCarvedBlock in chiselProgress.OverlayCarvedBlocks)
                {
                    string[] array = overlayCarvedBlock.Split(',');
                    if (array.Length == 3 && int.TryParse(array[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var result) && int.TryParse(array[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var result2) && int.TryParse(array[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var result3))
                    {
                        overlayCarvedBlocks.Add(new BlockPos(result, result2, result3, 0));
                    }
                }
            }
        }
        BuildPaletteToMaterialIdxMap();
        BuildOperationQueue();
        goalBlocksCache = myVox.GetVoxelBlocksReadOnly();
        touchedBlocks.Clear();
        verifyScope = null;
        paused = false;
        activeChiseling = true;
        verifying = false;
        isBreakingPhase = blocksToBreak.Count > 0;
        breakIndex = 0;
        currentIndex = 0;
        lastReportedProgress = -1;
        lastChiseledBlock = null;
        lastSentMs = 0L;
        FilterCompletedOperations();
        BuildAnchorQueue(blocksToBreak);
        ApplySpeedSettings();
        chiselRepair.Reset();
        lastToolMode = -1;
        sessionStartTimeMs = capi.ElapsedMilliseconds;
        sessionStartOps = CompletedOperations;
        lastSavedOps = CompletedOperations;
        ResetBreakTracking();
        if (blocksToBreak.Count == 0 && operationQueue.Count == 0)
        {
            activeChiseling = false;
            DeleteProgressFile();
        }
        else
        {
            int millisecondInterval = (capi.IsSinglePlayer ? 25 : 100);
            tickerID = capi.World.RegisterGameTickListener(ProcessTick, millisecondInterval);
            SaveProgress();
        }
    }

    public void PauseConveyor()
    {
        paused = true;
        StopScanProgress();
        capi.World.UnregisterGameTickListener(tickerID);
        if (settleCallbackId != 0)
        {
            capi.World.UnregisterCallback(settleCallbackId);
            settleCallbackId = 0L;
        }
        lastSentMs = 0L;
        beWaitSinceMs.Clear();
        SaveProgress();
    }

    public void ResumeConveyor()
    {
        paused = false;
        int millisecondInterval = (capi.IsSinglePlayer ? 25 : 100);
        tickerID = capi.World.RegisterGameTickListener(ProcessTick, millisecondInterval);
        reachBlocked = false;
        chiselMissing = false;
        hammerMissing = false;
        lastMissingMaterialName = null;
        lastWrongSideMessage = null;
        neededTurn = null;
        turnHintShown = false;
        mouseBusy = false;
        lastSentMs = 0L;
        // Breaks sent before the pause get a fresh wait instead of being counted as failed right away.
        lastLagMs = capi.ElapsedMilliseconds;
        breakBudget = 0f;
        StartPhaseClock();
        this.OnProgressChanged?.Invoke(ProgressPercent);
    }

    /// <summary>The run is over: nothing of it stays subscribed to the player's inventory.</summary>
    public void ReleaseInventory()
    {
        chiselRepair.Unwatch();
    }

    public void StopConveyor()
    {
        activeChiseling = false;
        rockGuard?.Clear();
        RockGuard.ClearWarning();
        StopScanProgress();
        verifying = false;
        paused = false;
        capi.World.UnregisterGameTickListener(tickerID);
        if (settleCallbackId != 0)
        {
            capi.World.UnregisterCallback(settleCallbackId);
            settleCallbackId = 0L;
        }
        if (!BreakOnly)
        {
            DeleteProgressFile();
        }
        materialsSentMs.Clear();
        beWaitSinceMs.Clear();
        carveMonoMapping = null;
    }

    private void SetupCarveMonoMappingIfNeeded()
    {
        carveMonoMapping = null;
        if (!PreserveSurroundings || (BaseMapping != null && !BaseMapping.IsEmpty))
        {
            return;
        }
        ItemStack itemStack = (capi.World.Player?.InventoryManager?.ActiveHotbarSlot)?.Itemstack;
        Block block = itemStack?.Block;
        if (block == null || block.BlockId == 0 || block.Code == null || itemStack.Collectible is ItemChisel)
        {
            return;
        }
        MaterialMapping materialMapping = new MaterialMapping();
        if (myVox.UsedPaletteIndices == null)
        {
            return;
        }
        AssetLocation loc = block.Code.Clone();
        foreach (byte usedPaletteIndex in myVox.UsedPaletteIndices)
        {
            materialMapping.Assign(usedPaletteIndex, loc);
        }
        if (!materialMapping.IsEmpty)
        {
            carveMonoMapping = materialMapping;
        }
    }

    private void BuildOperationQueue()
    {
        if (PreserveSurroundings)
        {
            if (AdditiveOverlay)
            {
                BuildOperationQueueCarveAdditive();
            }
            else
            {
                BuildOperationQueueCarve();
            }
            return;
        }
        operationQueue = new List<ChiselOperation>();
        deferredOps = new List<ChiselOperation>();
        baseQuotaNeeded.Clear();
        standInSlots.Clear();
        blocksToBreak = new List<BlockPos>();
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = GoalBlocks();
        if (ModSettings.Instance.BreakExtraBlocks)
        {
            // Skipped positions are still part of the model: never break them.
            HashSet<BlockPos> hashSet = new HashSet<BlockPos>(myVox.GetVoxelBlocksReadOnly().Keys);
            List<BlockPos> dimensionsBlocksList = myVox.GetDimensionsBlocksList();
            foreach (BlockPos item in dimensionsBlocksList)
            {
                // Blocks of switched-off materials (e.g. soil left out of a copy) stay as they are.
                if (!hashSet.Contains(item) && !myVox.HasExcludedVoxelsAt(item) && InPart(item))
                {
                    Block block = capi.World.BlockAccessor.GetBlock(item);
                    // Water and lava can't be broken: the server would refuse every packet.
                    if (block != null && block.BlockId != 0 && !block.IsLiquid())
                    {
                        blocksToBreak.Add(item);
                    }
                }
            }
            if (AlsoBreak != null)
            {
                blocksToBreak.AddRange(AlsoBreak.Where(InPart));
            }
        }
        // Top layer first: the box visibly shrinks from the top, and nothing is left hanging.
        blocksToBreak.Sort(delegate (BlockPos a, BlockPos blockPos)
        {
            int num = blockPos.Y.CompareTo(a.Y);
            if (num != 0)
            {
                return num;
            }
            num = a.X.CompareTo(blockPos.X);
            return (num != 0) ? num : a.Z.CompareTo(blockPos.Z);
        });
        if (BreakOnly)
        {
            return;
        }
        IOrderedEnumerable<KeyValuePair<BlockPos, VoxelBlockData>> orderedEnumerable = voxelBlocks.OrderBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return LayerOrder(keyValuePair.Key);
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.X;
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.Z;
        });
        byte b = byte.MaxValue;
        HashSet<byte> hashSet2 = null;
        MaterialMapping baseMapping = BaseMapping;
        if (baseMapping != null && !baseMapping.IsEmpty)
        {
            hashSet2 = new HashSet<byte>(baseMapping.Assignments.Keys);
            while (hashSet2.Contains(b) && b > 0)
            {
                b--;
            }
        }
        Dictionary<byte, byte> sameBlockCanon = BuildSameBlockPaletteCanon(baseMapping);
        byte[][] palette = myVox.Palette;
        List<KeyValuePair<BlockPos, VoxelBlockData>> ordered = orderedEnumerable.ToList();
        // World access stays on the main thread; the pure per-block planning runs on all cores.
        BlockEntityMicroBlock[] existing = new BlockEntityMicroBlock[ordered.Count];
        HashSet<byte>[] sameAsBase = new HashSet<byte>[ordered.Count];
        // Stairs and slabs standing there: chiselled they keep only their own shape, not the whole cube.
        bool[][] initShape = new bool[ordered.Count][];
        var sameAsBaseCache = new Dictionary<int, HashSet<byte>>();
        var shapeCache = new Dictionary<int, bool[]>();
        for (int i = 0; i < ordered.Count; i++)
        {
            existing[i] = capi.World.BlockAccessor.GetBlockEntity(ordered[i].Key) as BlockEntityMicroBlock;
            if (existing[i] == null)
            {
                sameAsBase[i] = PalettesMatchingWorldBlock(ordered[i].Key, sameAsBaseCache);
                initShape[i] = ChiselShapeOfWorldBlock(ordered[i].Key, shapeCache);
            }
        }
        List<ChiselOperation>[] opsPer = new List<ChiselOperation>[ordered.Count];
        List<ChiselOperation>[] deferredPer = new List<ChiselOperation>[ordered.Count];
        int[] baseQuota = new int[ordered.Count];
        byte baseIdx = b;
        HashSet<byte> mapped = hashSet2;
        Parallel.For(0, ordered.Count, delegate (int i)
        {
            if (existing[i] == null)
            {
                List<ChiselOperation> list = new List<ChiselOperation>();
                List<ChiselOperation> list2 = new List<ChiselOperation>();
                ComputeBlockOps(ordered[i].Key, ordered[i].Value, list, list2, baseIdx, mapped, palette, sameBlockCanon, sameAsBase[i], initShape[i]);
                opsPer[i] = list;
                deferredPer[i] = list2;
                baseQuota[i] = BaseQuotaNeeded(list, initShape[i], baseIdx);
            }
        });
        for (int i = 0; i < baseQuota.Length; i++)
        {
            if (baseQuota[i] > 0)
            {
                baseQuotaNeeded[ordered[i].Key] = baseQuota[i];
            }
        }
        int plainBlocks = 0, plainOps = 0, chiselBlocks = 0, chiselOps = 0;
        diffPerVoxelBlocks = 0;
        // Sized at once: growing by doubling took up to three times the queue's own memory for a moment.
        operationQueue.Capacity = opsPer.Sum(l => l?.Count ?? 0) + deferredPer.Sum(l => l?.Count ?? 0);
        for (int j = 0; j < ordered.Count; j++)
        {
            if (existing[j] != null)
            {
                int before = operationQueue.Count;
                AppendDiffOpsForBlock(ordered[j].Key, ordered[j].Value, existing[j], palette, operationQueue);
                chiselBlocks++;
                chiselOps += operationQueue.Count - before;
                continue;
            }
            operationQueue.AddRange(opsPer[j]);
            deferredOps.AddRange(deferredPer[j]);
            plainBlocks++;
            plainOps += opsPer[j].Count + deferredPer[j].Count;
            opsPer[j] = deferredPer[j] = null;
        }
        operationQueue.AddRange(deferredOps);
        deferredOps = null;
        capi.Logger.Notification(string.Format(CultureInfo.InvariantCulture,
            "[AutoChisel] queue: {0} ops. Plain blocks {1} -> {2} ops; already chisel blocks {3} -> {4} ops ({5} of them voxel by voxel); blocks to break {6}.",
            operationQueue.Count, plainBlocks, plainOps, chiselBlocks, chiselOps, diffPerVoxelBlocks, blocksToBreak.Count));
    }

    private void BuildOperationQueueCarve()
    {
        operationQueue = new List<ChiselOperation>();
        deferredOps = new List<ChiselOperation>();
        blocksToBreak = new List<BlockPos>();
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = GoalBlocks();
        IOrderedEnumerable<KeyValuePair<BlockPos, VoxelBlockData>> orderedEnumerable = voxelBlocks.OrderBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return LayerOrder(keyValuePair.Key);
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.X;
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.Z;
        });
        // Every model voxel gets its material; the voxels around it are left alone. An add stroke overwrites
        // exactly its cube, so cubes made only of one colour can go in one big stroke.
        foreach (KeyValuePair<BlockPos, VoxelBlockData> item in orderedEnumerable)
        {
            BlockPos key = item.Key;
            VoxelBlockData value = item.Value;
            var byColour = new Dictionary<byte, bool[,,]>();
            var counts = new Dictionary<byte, int>();
            for (int num = 0; num < 16; num++)
            {
                for (int num2 = 0; num2 < 16; num2++)
                {
                    for (int num3 = 0; num3 < 16; num3++)
                    {
                        if (value.Voxels[num, num2, num3])
                        {
                            byte paletteIdx = value.MaterialIndex[num, num2, num3];
                            if (!byColour.TryGetValue(paletteIdx, out var mask))
                            {
                                byColour[paletteIdx] = mask = new bool[16, 16, 16];
                                counts[paletteIdx] = 0;
                            }
                            mask[num, num2, num3] = true;
                            counts[paletteIdx]++;
                        }
                    }
                }
            }
            var blockOps = new List<ChiselOperation>();
            foreach (KeyValuePair<byte, bool[,,]> kv in byColour)
            {
                GenerateHierarchicalOps(key, kv.Value, counts[kv.Key], isRemove: false, blockOps, kv.Key);
            }
            // The cubes don't overlap, so group them by brush size: fewer tool-mode switches.
            operationQueue.AddRange(blockOps.OrderByDescending(o => o.BrushSize));
        }
    }

    private void BuildOperationQueueCarveAdditive()
    {
        operationQueue = new List<ChiselOperation>();
        deferredOps = new List<ChiselOperation>();
        blocksToBreak = new List<BlockPos>();
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = GoalBlocks();
        IOrderedEnumerable<KeyValuePair<BlockPos, VoxelBlockData>> orderedEnumerable = voxelBlocks.OrderBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return LayerOrder(keyValuePair.Key);
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.X;
        }).ThenBy(delegate (KeyValuePair<BlockPos, VoxelBlockData> kvp)
        {
            KeyValuePair<BlockPos, VoxelBlockData> keyValuePair = kvp;
            return keyValuePair.Key.Z;
        });
        MaterialMapping activeMapping = ActiveMapping;
        Dictionary<byte, byte> dictionary = BuildSameBlockPaletteCanon(activeMapping);
        byte b = byte.MaxValue;
        HashSet<byte> hashSet = null;
        if (activeMapping != null && !activeMapping.IsEmpty)
        {
            hashSet = new HashSet<byte>(activeMapping.Assignments.Keys);
            while (hashSet.Contains(b) && b > 0)
            {
                b--;
            }
        }
        byte[][] palette = myVox.Palette;
        foreach (KeyValuePair<BlockPos, VoxelBlockData> item in orderedEnumerable)
        {
            BlockPos key = item.Key;
            VoxelBlockData value = item.Value;
            if (overlayCarvedBlocks.Contains(key) || (!overlayClassificationPrimed && capi.World.BlockAccessor.GetChunkAtBlockPos(key) != null && (!(capi.World.BlockAccessor.GetBlock(key) is BlockMicroBlock) || (capi.World.BlockAccessor.GetBlockEntity(key) is BlockEntityMicroBlock be && IsMicroblockCompletelyFull(be)))))
            {
                overlayCarvedBlocks.Add(key);
                int count = operationQueue.Count;
                ComputeBlockOps(key, value, operationQueue, deferredOps, b, hashSet, palette, dictionary, PalettesMatchingWorldBlock(key, null));
                if (operationQueue.Count == count)
                {
                    operationQueue.Add(new ChiselOperation(key, 0, 0, 0, 1, isRemove: false, value.MaterialIndex[0, 0, 0]));
                }
                continue;
            }
            Dictionary<byte, bool[,,]> dictionary2 = new Dictionary<byte, bool[,,]>();
            Dictionary<byte, int> dictionary3 = new Dictionary<byte, int>();
            for (int num = 0; num < 16; num++)
            {
                for (int num2 = 0; num2 < 16; num2++)
                {
                    for (int num3 = 0; num3 < 16; num3++)
                    {
                        if (value.Voxels[num, num2, num3])
                        {
                            byte key2 = value.MaterialIndex[num, num2, num3];
                            if (dictionary != null && dictionary.TryGetValue(key2, out var value2))
                            {
                                key2 = value2;
                            }
                            if (!dictionary2.TryGetValue(key2, out var value3))
                            {
                                bool[,,] array = (dictionary2[key2] = new bool[16, 16, 16]);
                                bool[,,] array3 = array;
                                value3 = array3;
                                dictionary3[key2] = 0;
                            }
                            value3[num, num2, num3] = true;
                            dictionary3[key2]++;
                        }
                    }
                }
            }
            var blockOps = new List<ChiselOperation>();
            foreach (KeyValuePair<byte, bool[,,]> item2 in dictionary2)
            {
                GenerateHierarchicalOps(key, item2.Value, dictionary3[item2.Key], isRemove: false, blockOps, item2.Key);
            }
            operationQueue.AddRange(blockOps.OrderByDescending(o => o.BrushSize));
        }
        operationQueue.AddRange(deferredOps);
        deferredOps = null;
    }

    /// <summary>
    /// Palette indices assigned to the very block that stands at pos. Once chiselled that block is material
    /// slot 0, so those voxels already have the right material and need no colouring strokes.
    /// </summary>
    private HashSet<byte> PalettesMatchingWorldBlock(BlockPos pos, Dictionary<int, HashSet<byte>> cache)
    {
        MaterialMapping mapping = ActiveMapping;
        if (mapping == null || mapping.IsEmpty)
        {
            return null;
        }
        int worldId;
        if (capi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityMicroBlock be)
        {
            worldId = (be.BlockIds != null && be.BlockIds.Length > 0) ? be.BlockIds[0] : 0;
        }
        else
        {
            worldId = capi.World.BlockAccessor.GetBlock(pos)?.Id ?? 0;
        }
        if (worldId == 0)
        {
            return null;
        }
        if (cache != null && cache.TryGetValue(worldId, out var hit))
        {
            return hit;
        }
        HashSet<byte> res = null;
        foreach (KeyValuePair<byte, string> a in mapping.Assignments)
        {
            if (mapping.TryGet(a.Key, out var loc) && capi.World.GetBlock(loc)?.Id == worldId)
            {
                (res ??= new HashSet<byte>()).Add(a.Key);
            }
        }
        if (cache != null)
        {
            cache[worldId] = res;
        }
        return res;
    }

    private static bool IsMicroblockCompletelyFull(BlockEntityMicroBlock be)
    {
        try
        {
            be.ConvertToVoxels(out var voxels, out var materials);
            if (voxels == null || materials == null)
            {
                return false;
            }
            byte b = materials[0, 0, 0];
            for (int i = 0; i < 16; i++)
            {
                for (int j = 0; j < 16; j++)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        if (!voxels[i, j, k])
                        {
                            return false;
                        }
                        if (materials[i, j, k] != b)
                        {
                            return false;
                        }
                    }
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private int FilterCompletedOperations()
    {
        if (operationQueue == null || operationQueue.Count == 0)
        {
            return 0;
        }
        Dictionary<BlockPos, BoolArray16x16x16> dictionary = new Dictionary<BlockPos, BoolArray16x16x16>();
        int num = ((!isBreakingPhase) ? currentIndex : 0);
        for (int i = num; i < operationQueue.Count; i++)
        {
            BlockPos block = operationQueue[i].Block;
            if (!dictionary.ContainsKey(block))
            {
                BlockEntity blockEntity = capi.World.BlockAccessor.GetBlockEntity(block);
                if (blockEntity is BlockEntityMicroBlock blockEntityMicroBlock)
                {
                    blockEntityMicroBlock.ConvertToVoxels(out var voxels, out var _);
                    dictionary[block] = voxels;
                }
            }
        }
        if (dictionary.Count == 0)
        {
            return 0;
        }
        List<ChiselOperation> list = new List<ChiselOperation>(operationQueue.Count);
        int num2 = 0;
        for (int j = 0; j < operationQueue.Count; j++)
        {
            if (!isBreakingPhase && j < currentIndex)
            {
                list.Add(operationQueue[j]);
                continue;
            }
            ChiselOperation item = operationQueue[j];
            if (!item.IsRemove || !dictionary.TryGetValue(item.Block, out var value))
            {
                list.Add(item);
                continue;
            }
            bool flag = true;
            for (int k = 0; k < item.BrushSize && flag; k++)
            {
                for (int l = 0; l < item.BrushSize && flag; l++)
                {
                    for (int m = 0; m < item.BrushSize && flag; m++)
                    {
                        int num3 = item.X + k;
                        int num4 = item.Y + l;
                        int num5 = item.Z + m;
                        if (num3 < 16 && num4 < 16 && num5 < 16 && value[num3, num4, num5])
                        {
                            flag = false;
                        }
                    }
                }
            }
            if (flag)
            {
                num2++;
            }
            else
            {
                list.Add(item);
            }
        }
        if (num2 > 0)
        {
            operationQueue = list;
        }
        if (isBreakingPhase && blocksToBreak != null)
        {
            List<BlockPos> list2 = new List<BlockPos>();
            int num6 = 0;
            for (int n = 0; n < blocksToBreak.Count; n++)
            {
                if (n < breakIndex)
                {
                    list2.Add(blocksToBreak[n]);
                    continue;
                }
                Block block2 = capi.World.BlockAccessor.GetBlock(blocksToBreak[n]);
                if (block2 != null && block2.BlockId != 0)
                {
                    list2.Add(blocksToBreak[n]);
                }
                else
                {
                    num6++;
                }
            }
            if (num6 > 0)
            {
                blocksToBreak = list2;
                num2 += num6;
            }
        }
        return num2;
    }

    // Planner class for "the block's own material" (slot 0): unmapped colours and colours mapped to the block itself.
    private const int BaseClass = 256;

    /// <summary>Blocks that had to use the old plan (diagnostics).</summary>
    public static int LayeredFallbacks;

    /// <summary>Slabs / stairs in the world whose half holds nothing of the model: left alone (diagnostics).</summary>
    public static int PartialUnplannable;

    /// <summary>Chisel blocks already standing that got no layered plan and are fixed voxel by voxel (diagnostics).</summary>
    private int diffPerVoxelBlocks;

    /// <summary>
    /// Voxel shape a plain block at pos keeps when chiselled: its collision boxes for "chiselShapeFromCollisionBox"
    /// blocks (stairs, slabs); null for a whole cube.
    /// </summary>
    private bool[] ChiselShapeOfWorldBlock(BlockPos pos, Dictionary<int, bool[]> cache)
    {
        Block b = capi.World.BlockAccessor.GetBlock(pos);
        if (b == null || b.Id == 0)
        {
            return null;
        }
        if (cache.TryGetValue(b.Id, out bool[] hit))
        {
            return hit;
        }
        bool[] shape = null;
        try
        {
            if (b.Attributes?["chiselShapeFromCollisionBox"].AsBool(false) == true)
            {
                shape = SchematicConverter.ShapeFromBoxes(b.CollisionBoxes, out int _);
            }
        }
        catch
        {
            shape = null;
        }
        cache[b.Id] = shape;
        return shape;
    }

    /// <summary>
    /// Plans a block that is still whole (one material everywhere) with layered strokes; falls back to the
    /// old remove-then-colour plan when no safe layered plan exists.
    /// sameAsBase: palette indices whose assigned block is the block that stands there (already slot 0).
    /// </summary>
    private static void ComputeBlockOps(BlockPos blockPos, VoxelBlockData goalData, List<ChiselOperation> ops, List<ChiselOperation> deferred, byte baseIdx = 0, HashSet<byte> mappedIndices = null, byte[][] palette = null, Dictionary<byte, byte> sameBlockCanon = null, HashSet<byte> sameAsBase = null, bool[] initShape = null)
    {
        if (goalData.VoxelCount == 0)
        {
            return;
        }
        int[] target = GoalClasses(goalData, baseIdx, mappedIndices, palette, sameBlockCanon, sameAsBase);
        int[] init = new int[4096];
        if (initShape != null)
        {
            // A slab or stairs: only its own voxels exist once chiselled.
            for (int i = 0; i < 4096; i++)
            {
                init[i] = initShape[i] ? BaseClass : LayeredPlanner.Empty;
            }
        }
        else
        {
            Array.Fill(init, BaseClass);
        }
        List<LayeredPlanner.Stroke> strokes = LayeredPlanner.Plan(init, target, null, _ => true, _ => 4096);
        if (strokes == null && initShape != null)
        {
            // No plan keeps one of the block's own voxels all the way (the model has nothing inside its half):
            // any cut would make it vanish. Leave it as it is; the end report names such positions.
            Interlocked.Increment(ref PartialUnplannable);
            return;
        }
        if (strokes == null)
        {
            Interlocked.Increment(ref LayeredFallbacks);
            ComputeBlockOpsLegacy(blockPos, goalData, ops, deferred, baseIdx, mappedIndices, palette, sameBlockCanon);
            return;
        }
        foreach (LayeredPlanner.Stroke s in strokes)
        {
            byte idx = s.IsRemove ? (byte)0 : (s.Class == BaseClass ? baseIdx : (byte)s.Class);
            ops.Add(new ChiselOperation(blockPos, s.X, s.Y, s.Z, s.Size, s.IsRemove, idx));
        }
    }

    /// <summary>
    /// The most quota the strokes of a slab or stairs ask of the block's own material: at every "add" stroke the game
    /// wants the voxels of that material already there plus the whole cube of the stroke. 0 when what the block
    /// brings (its own shape) is enough.
    /// </summary>
    private static int BaseQuotaNeeded(List<ChiselOperation> ops, bool[] initShape, byte baseIdx)
    {
        if (initShape == null)
        {
            return 0;
        }
        bool[] own = (bool[])initShape.Clone();
        int brought = 0;
        foreach (bool v in own)
        {
            brought += v ? 1 : 0;
        }
        int have = brought;
        int peak = 0;
        foreach (ChiselOperation op in ops)
        {
            bool adds = !op.IsRemove && op.PaletteIdx == baseIdx;
            if (adds)
            {
                peak = Math.Max(peak, have + op.BrushSize * op.BrushSize * op.BrushSize);
            }
            for (int x = op.X; x < op.X + op.BrushSize; x++)
            {
                for (int y = op.Y; y < op.Y + op.BrushSize; y++)
                {
                    for (int z = op.Z; z < op.Z + op.BrushSize; z++)
                    {
                        int i = (x * 16 + y) * 16 + z;
                        if (own[i] != adds)
                        {
                            own[i] = adds;
                            have += adds ? 1 : -1;
                        }
                    }
                }
            }
        }
        return peak > brought ? peak : 0;
    }

    /// <summary>Target class of every voxel, picked the same way the colouring pass does (incl. the 254-colour cap).</summary>
    private static int[] GoalClasses(VoxelBlockData goalData, byte baseIdx, HashSet<byte> mappedIndices, byte[][] palette, Dictionary<byte, byte> sameBlockCanon, HashSet<byte> sameAsBase)
    {
        int[] res = new int[4096];
        FillGoalClasses(goalData, baseIdx, mappedIndices, palette, sameBlockCanon, sameAsBase, res, new Dictionary<byte, int>());
        return res;
    }

    /// <summary><see cref="GoalClasses"/> into the caller's array; <paramref name="used"/> is a scratch dictionary.</summary>
    private static void FillGoalClasses(VoxelBlockData goalData, byte baseIdx, HashSet<byte> mappedIndices, byte[][] palette, Dictionary<byte, byte> sameBlockCanon, HashSet<byte> sameAsBase, int[] res, Dictionary<byte, int> used)
    {
        bool coloured = mappedIndices != null && mappedIndices.Count > 0;
        used.Clear();
        if (coloured)
        {
            for (int x = 0; x < 16; x++)
                for (int y = 0; y < 16; y++)
                    for (int z = 0; z < 16; z++)
                    {
                        if (!goalData.Voxels[x, y, z]) continue;
                        byte b = goalData.MaterialIndex[x, y, z];
                        if (sameBlockCanon != null && sameBlockCanon.TryGetValue(b, out byte cb)) b = cb;
                        if (b != baseIdx && mappedIndices.Contains(b))
                        {
                            used.TryGetValue(b, out int n);
                            used[b] = n + 1;
                        }
                    }
        }
        // A chisel block holds at most 255 materials: keep the 254 most used colours, map the rest to the nearest kept one.
        Dictionary<byte, byte> remap = null;
        if (used.Count >= 255)
        {
            var list = new List<KeyValuePair<byte, int>>(used);
            list.Sort((a, b) => { int r = b.Value.CompareTo(a.Value); return r != 0 ? r : a.Key.CompareTo(b.Key); });
            var kept = new HashSet<byte>();
            for (int i = 0; i < list.Count && kept.Count < 254; i++) kept.Add(list[i].Key);
            remap = new Dictionary<byte, byte>();
            foreach (var kv in list)
            {
                if (!kept.Contains(kv.Key)) remap[kv.Key] = NearestAllowedPaletteIdx(kv.Key, kept, palette);
            }
        }
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                {
                    int idx = LayeredPlanner.Idx(x, y, z);
                    if (!goalData.Voxels[x, y, z]) { res[idx] = LayeredPlanner.Empty; continue; }
                    int cls = BaseClass;
                    if (coloured)
                    {
                        byte b = goalData.MaterialIndex[x, y, z];
                        if (sameBlockCanon != null && sameBlockCanon.TryGetValue(b, out byte cb)) b = cb;
                        if (used.ContainsKey(b))
                        {
                            if (remap != null && remap.TryGetValue(b, out byte rb)) b = rb;
                            cls = (sameAsBase != null && sameAsBase.Contains(b)) ? BaseClass : b;
                        }
                    }
                    res[idx] = cls;
                }
    }

    private static void ComputeBlockOpsLegacy(BlockPos blockPos, VoxelBlockData goalData, List<ChiselOperation> ops, List<ChiselOperation> deferred, byte baseIdx = 0, HashSet<byte> mappedIndices = null, byte[][] palette = null, Dictionary<byte, byte> sameBlockCanon = null)
    {
        bool[,,] array = new bool[16, 16, 16];
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    array[i, j, k] = true;
                }
            }
        }
        int voxelCount = goalData.VoxelCount;
        switch (voxelCount)
        {
            case 4096:
                AppendColoringOps(blockPos, goalData, ops, baseIdx, mappedIndices, palette, sameBlockCanon);
                return;
            case 0:
                return;
        }
        bool allowRebuild = voxelCount >= 3072;
        int remainingSolid = 4096;
        int[] brushSizes = VoxelConstants.BrushSizes;
        int[] array2 = brushSizes;
        int[] array3 = array2;
        foreach (int num in array3)
        {
            int num2 = num;
            for (int m = 0; m < 16; m += num2)
            {
                for (int n = 0; n < 16; n += num2)
                {
                    for (int num3 = 0; num3 < 16; num3 += num2)
                    {
                        ProcessSubBlock(blockPos, goalData, array, m, n, num3, num, ref remainingSolid, ops, deferred, allowRebuild);
                    }
                }
            }
        }
        AppendColoringOps(blockPos, goalData, ops, baseIdx, mappedIndices, palette, sameBlockCanon);
    }

    private static Dictionary<byte, byte> BuildSameBlockPaletteCanon(MaterialMapping mapping)
    {
        if (mapping == null || mapping.IsEmpty)
        {
            return null;
        }
        Dictionary<string, byte> dictionary = new Dictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        foreach (KeyValuePair<byte, string> assignment in mapping.Assignments)
        {
            if (!string.IsNullOrEmpty(assignment.Value) && (!dictionary.TryGetValue(assignment.Value, out var value) || assignment.Key < value))
            {
                dictionary[assignment.Value] = assignment.Key;
            }
        }
        Dictionary<byte, byte> dictionary2 = null;
        foreach (KeyValuePair<byte, string> assignment2 in mapping.Assignments)
        {
            if (string.IsNullOrEmpty(assignment2.Value))
            {
                continue;
            }
            byte b = dictionary[assignment2.Value];
            if (b != assignment2.Key)
            {
                if (dictionary2 == null)
                {
                    dictionary2 = new Dictionary<byte, byte>();
                }
                dictionary2[assignment2.Key] = b;
            }
        }
        return dictionary2;
    }

    private static void AppendColoringOps(BlockPos blockPos, VoxelBlockData goalData, List<ChiselOperation> ops, byte baseIdx, HashSet<byte> mappedIndices, byte[][] palette, Dictionary<byte, byte> sameBlockCanon = null)
    {
        if (mappedIndices == null || mappedIndices.Count == 0)
        {
            return;
        }
        HashSet<byte> hashSet = new HashSet<byte>();
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    if (goalData.Voxels[i, j, k])
                    {
                        byte b = goalData.MaterialIndex[i, j, k];
                        if (sameBlockCanon != null && sameBlockCanon.TryGetValue(b, out var value))
                        {
                            b = value;
                        }
                        if (b != baseIdx && mappedIndices.Contains(b))
                        {
                            hashSet.Add(b);
                        }
                    }
                }
            }
        }
        HashSet<byte> hashSet2 = hashSet;
        Dictionary<byte, byte> dictionary = null;
        if (hashSet.Count >= 255)
        {
            Dictionary<byte, int> dictionary2 = new Dictionary<byte, int>();
            for (int l = 0; l < 16; l++)
            {
                for (int m = 0; m < 16; m++)
                {
                    for (int n = 0; n < 16; n++)
                    {
                        if (!goalData.Voxels[l, m, n])
                        {
                            continue;
                        }
                        byte b2 = goalData.MaterialIndex[l, m, n];
                        if (sameBlockCanon != null && sameBlockCanon.TryGetValue(b2, out var value2))
                        {
                            b2 = value2;
                        }
                        if (hashSet.Contains(b2))
                        {
                            if (!dictionary2.ContainsKey(b2))
                            {
                                dictionary2[b2] = 0;
                            }
                            dictionary2[b2]++;
                        }
                    }
                }
            }
            List<KeyValuePair<byte, int>> list = new List<KeyValuePair<byte, int>>(dictionary2);
            list.Sort(delegate (KeyValuePair<byte, int> a, KeyValuePair<byte, int> keyValuePair)
            {
                int num5 = keyValuePair.Value.CompareTo(a.Value);
                return (num5 != 0) ? num5 : a.Key.CompareTo(keyValuePair.Key);
            });
            hashSet2 = new HashSet<byte>();
            for (int num = 0; num < list.Count; num++)
            {
                if (hashSet2.Count >= 254)
                {
                    break;
                }
                hashSet2.Add(list[num].Key);
            }
            dictionary = new Dictionary<byte, byte>();
            foreach (KeyValuePair<byte, int> item in list)
            {
                byte key = item.Key;
                if (!hashSet2.Contains(key))
                {
                    byte value3 = NearestAllowedPaletteIdx(key, hashSet2, palette);
                    dictionary[key] = value3;
                }
            }
        }
        Dictionary<byte, bool[,,]> dictionary3 = new Dictionary<byte, bool[,,]>();
        Dictionary<byte, int> dictionary4 = new Dictionary<byte, int>();
        for (int num2 = 0; num2 < 16; num2++)
        {
            for (int num3 = 0; num3 < 16; num3++)
            {
                for (int num4 = 0; num4 < 16; num4++)
                {
                    if (!goalData.Voxels[num2, num3, num4])
                    {
                        continue;
                    }
                    byte value4 = goalData.MaterialIndex[num2, num3, num4];
                    if (sameBlockCanon != null && sameBlockCanon.TryGetValue(value4, out var value5))
                    {
                        value4 = value5;
                    }
                    if (value4 != baseIdx && (hashSet2.Contains(value4) || (dictionary != null && dictionary.TryGetValue(value4, out value4))))
                    {
                        if (!dictionary3.TryGetValue(value4, out var value6))
                        {
                            bool[,,] array = (dictionary3[value4] = new bool[16, 16, 16]);
                            bool[,,] array3 = array;
                            value6 = array3;
                            dictionary4[value4] = 0;
                        }
                        value6[num2, num3, num4] = true;
                        dictionary4[value4]++;
                    }
                }
            }
        }
        foreach (KeyValuePair<byte, bool[,,]> item2 in dictionary3)
        {
            GenerateHierarchicalOps(blockPos, item2.Value, dictionary4[item2.Key], isRemove: false, ops, item2.Key);
        }
    }

    private static byte NearestAllowedPaletteIdx(byte droppedIdx, HashSet<byte> allowed, byte[][] palette)
    {
        if (allowed == null || allowed.Count == 0)
        {
            return droppedIdx;
        }
        if (palette == null || droppedIdx >= palette.Length || palette[droppedIdx] == null)
        {
            using (HashSet<byte>.Enumerator enumerator = allowed.GetEnumerator())
            {
                if (enumerator.MoveNext())
                {
                    return enumerator.Current;
                }
            }
            return droppedIdx;
        }
        byte[] array = palette[droppedIdx];
        int num = array[0];
        int num2 = array[1];
        int num3 = array[2];
        byte result = 0;
        int num4 = int.MaxValue;
        bool flag = false;
        foreach (byte item in allowed)
        {
            if (item < palette.Length && palette[item] != null)
            {
                byte[] array2 = palette[item];
                int num5 = array2[0] - num;
                int num6 = array2[1] - num2;
                int num7 = array2[2] - num3;
                int num8 = num5 * num5 + num6 * num6 + num7 * num7;
                if (num8 < num4)
                {
                    num4 = num8;
                    result = item;
                    flag = true;
                }
            }
        }
        if (!flag)
        {
            using (HashSet<byte>.Enumerator enumerator3 = allowed.GetEnumerator())
            {
                if (enumerator3.MoveNext())
                {
                    return enumerator3.Current;
                }
            }
            return droppedIdx;
        }
        return result;
    }

    private static void ProcessSubBlock(BlockPos blockPos, VoxelBlockData goalData, bool[,,] currentState, int sx, int sy, int sz, int brushSize, ref int remainingSolid, List<ChiselOperation> ops, List<ChiselOperation> deferred, bool allowRebuild)
    {
        int num = brushSize * brushSize * brushSize;
        int num2 = 0;
        int num3 = 0;
        for (int i = 0; i < brushSize; i++)
        {
            for (int j = 0; j < brushSize; j++)
            {
                for (int k = 0; k < brushSize; k++)
                {
                    int num4 = sx + i;
                    int num5 = sy + j;
                    int num6 = sz + k;
                    if (currentState[num4, num5, num6])
                    {
                        num2++;
                    }
                    if (goalData.Voxels[num4, num5, num6])
                    {
                        num3++;
                    }
                }
            }
        }
        if (num2 == 0)
        {
            return;
        }
        if (num3 == 0 && num2 == num)
        {
            if (remainingSolid - num <= 0 && brushSize == 1)
            {
                deferred.Add(new ChiselOperation(blockPos, sx, sy, sz, 1, isRemove: true, 0));
            }
            else
            {
                if (remainingSolid - num <= 0 && brushSize > 1)
                {
                    return;
                }
                ops.Add(new ChiselOperation(blockPos, sx, sy, sz, brushSize, isRemove: true, 0));
                for (int l = 0; l < brushSize; l++)
                {
                    for (int m = 0; m < brushSize; m++)
                    {
                        for (int n = 0; n < brushSize; n++)
                        {
                            currentState[sx + l, sy + m, sz + n] = false;
                        }
                    }
                }
                remainingSolid -= num2;
            }
        }
        else if (allowRebuild && num3 > 0 && brushSize > 1 && num2 == num && num3 < num / 3 && remainingSolid - num > 0)
        {
            ops.Add(new ChiselOperation(blockPos, sx, sy, sz, brushSize, isRemove: true, 0));
            for (int num7 = 0; num7 < brushSize; num7++)
            {
                for (int num8 = 0; num8 < brushSize; num8++)
                {
                    for (int num9 = 0; num9 < brushSize; num9++)
                    {
                        if (goalData.Voxels[sx + num7, sy + num8, sz + num9])
                        {
                            ops.Add(new ChiselOperation(blockPos, sx + num7, sy + num8, sz + num9, 1, isRemove: false, 0));
                        }
                    }
                }
            }
            for (int num10 = 0; num10 < brushSize; num10++)
            {
                for (int num11 = 0; num11 < brushSize; num11++)
                {
                    for (int num12 = 0; num12 < brushSize; num12++)
                    {
                        currentState[sx + num10, sy + num11, sz + num12] = goalData.Voxels[sx + num10, sy + num11, sz + num12];
                    }
                }
            }
            remainingSolid -= num - num3;
        }
        else if (brushSize == 1 && num3 == 0 && num2 > 0)
        {
            if (remainingSolid <= 1)
            {
                deferred.Add(new ChiselOperation(blockPos, sx, sy, sz, 1, isRemove: true, 0));
                return;
            }
            ops.Add(new ChiselOperation(blockPos, sx, sy, sz, 1, isRemove: true, 0));
            currentState[sx, sy, sz] = false;
            remainingSolid--;
        }
    }

    private void ProcessTick(float dt)
    {
        if (!activeChiseling)
        {
            return;
        }
        if (chiselRepair.RecoverIfNeeded())
        {
            lastToolMode = -1;   // the chisel came back through the server: its tool mode is set again
        }
        bool hasChisel = ChiselDetector();
        bool hasHammer = HammerDetector();
        SetChiselMissing(!hasChisel);
        SetHammerMissing(!hasHammer);
        if (!hasChisel || !hasHammer)
        {
            return;
        }
        RefreshSpeedSettings();
        long elapsedMilliseconds = capi.ElapsedMilliseconds;
        if (!isBreakingPhase && chiselRepair.Tick(opsPerSecond))
        {
            // The repaired chisel is a new stack: its tool mode is set again before the next operation.
            lastToolMode = -1;
            return;
        }
        if (PausedForServerLag(elapsedMilliseconds))
        {
            if (!isBreakingPhase)
            {
                diagLag += dt;
                diagTime += dt;
            }
            return;
        }
        if (rockGuard != null && rockGuard.Active)
        {
            // Rock that would break off first becomes a chisel block; breaking and chiselling wait for it.
            // Like the conversion before a block's first stroke, these don't count against the chisel speed.
            float free = RockGuard.PerTick;
            RockGuard.State gs = rockGuard.Tick(ref free);
            SetReachBlocked(gs == RockGuard.State.OutOfReach);
            if (gs != RockGuard.State.Done)
            {
                return;
            }
            ReportGuardResult();
            // What follows sets its own tool mode again.
            lastToolMode = -1;
            lastChiseledBlock = null;
            return;
        }
        if (isBreakingPhase)
        {
            // Breaking has its own speed and runs alone; chiselling starts on the tick after it ends.
            if (!ProcessBreaking(elapsedMilliseconds, dt))
            {
                return;
            }
            if (!isBreakingPhase)
            {
                if (BreakOnly)
                {
                    activeChiseling = false;
                    capi.World.UnregisterGameTickListener(tickerID);
                    OnBreakingDone?.Invoke();
                    return;
                }
                StartPhaseClock();
            }
            lastSentMs = elapsedMilliseconds;
            ReportProgress();
            return;
        }
        // Ops per second, independent of the tick length; at most 0.1 s can pile up.
        opsBudget = Math.Min(opsBudget + opsPerSecond * dt, Math.Max(1f, opsPerSecond * 0.1f));
        int opsThisTick = (int)opsBudget;
        int num = 0;
        int stall = StallNone;
        CheckPendingConversions(elapsedMilliseconds);
        while (!isBreakingPhase && num < opsThisTick && currentIndex < operationQueue.Count)
        {
            ChiselOperation chiselOperation = operationQueue[currentIndex];
            if (!IsBlockInReach(chiselOperation.Block, ServerReach.ChiselOpSlack(capi, chiselOperation.Block)))
            {
                SetReachBlocked(blocked: true);
                diagReach += dt;
                diagTime += dt;
                return;
            }
            SetReachBlocked(blocked: false);
            if (lastChiseledBlock == null || !lastChiseledBlock.Equals(chiselOperation.Block))
            {
                Block block2 = capi.World.BlockAccessor.GetBlock(chiselOperation.Block);
                bool air = block2 == null || block2.BlockId == 0;
                if (!air && !refusedBlocks.ContainsKey(chiselOperation.Block) && CannotChisel(chiselOperation.Block, block2))
                {
                    Refuse(chiselOperation.Block);
                }
                if (air || refusedBlocks.ContainsKey(chiselOperation.Block))
                {
                    skippedAirBlocks += air ? 1 : 0;
                    BlockPos block3 = chiselOperation.Block;
                    while (currentIndex < operationQueue.Count && operationQueue[currentIndex].Block.Equals(block3))
                    {
                        currentIndex++;
                    }
                    continue;
                }
                if (CursorHoldsBlock())
                {
                    stall = StallLocal;
                    break;
                }
                // A chisel block whose data hasn't come (or that has none): a stroke at it makes the server throw too.
                if (block2 is BlockMicroBlock && !ServerHasChiselBlock(chiselOperation.Block))
                {
                    stall = StallLocal;
                    break;
                }
                EnsureChiselBlock(chiselOperation.Block);
                if (!capi.IsSinglePlayer)
                {
                    ConvertAhead(elapsedMilliseconds);
                }
                lastChiseledBlock = chiselOperation.Block;
                lastToolMode = -1;
                if (!EnsureMaterialsForBlock(chiselOperation.Block))
                {
                    stall = StallLocal;
                    lastChiseledBlock = null;
                    break;
                }
                diagBlocks++;
                if (blockPaletteToMatIdx == null || !blockPaletteToMatIdx.TryGetValue(chiselOperation.Block, out var value) || value.Count <= 0)
                {
                    CheckAndFixPartialBlock(chiselOperation.Block);
                }
            }
            if (currentIndex >= operationQueue.Count)
            {
                break;
            }
            chiselOperation = operationQueue[currentIndex];
            if (chiselOperation.ToolMode != lastToolMode && CursorHoldsBlock())
            {
                stall = StallLocal;
                break;
            }
            EnsureToolMode(chiselOperation.ToolMode, chiselOperation.Block);
            SendChiselPacket(materialIdx: (byte)(chiselOperation.IsRemove ? 1 : ResolveAddMatIdx(chiselOperation)), pos: chiselOperation.Block, x: chiselOperation.X, y: chiselOperation.Y, z: chiselOperation.Z, isRemove: chiselOperation.IsRemove, brushSize: chiselOperation.BrushSize);
            currentIndex++;
            num++;
        }
        opsBudget -= num;
        diagOps += num;
        if (stall == StallLocal)
        {
            diagWaitLocal += dt;
        }
        else if (num >= opsThisTick)
        {
            diagAtLimit += dt;
        }
        diagTime += dt;
        LogSpeedDiagnostics(elapsedMilliseconds);
        if (!isBreakingPhase && currentIndex >= operationQueue.Count)
        {
            FinishChiseling();
            return;
        }
        lastSentMs = elapsedMilliseconds;
        ReportProgress();
    }

    // ---- conversion watch: nothing waits for the chisel block to appear, but a block that never becomes one
    // (the server refused it) is still reported, like before.
    private readonly Queue<(BlockPos Pos, long SentMs)> pendingConversions = new Queue<(BlockPos, long)>();

    private void CheckPendingConversions(long now)
    {
        long timeout = capi.IsSinglePlayer ? 4000L : 8000L;
        for (int n = 0; n < 64 && pendingConversions.Count > 0; n++)
        {
            var p = pendingConversions.Peek();
            if (capi.World.BlockAccessor.GetBlockEntity(p.Pos) is BlockEntityChisel)
            {
                pendingConversions.Dequeue();
                continue;
            }
            // A lag spike delays the answer, so the wait restarts after it.
            if (now - Math.Max(p.SentMs, lastLagMs) < timeout)
            {
                break;
            }
            // At high speed the server can be many seconds behind, so a late block is not a refused one.
            // Blocks that really never became chisel blocks are reported once, when the run finishes.
            pendingConversions.Dequeue();
        }
    }

    // ---- speed diagnostics: every 15 s one log line says where the chiselling time went.
    private const int StallNone = 0;

    // Waiting on the player: something on the cursor, no chisel, a material missing from the inventory.
    private const int StallLocal = 1;

    private long diagLastLogMs;

    private float diagTime;

    private float diagAtLimit;

    private float diagWaitLocal;

    private float diagLag;

    private float diagReach;

    private int diagOps;

    private int diagBlocks;

    private void LogSpeedDiagnostics(long now)
    {
        if (diagLastLogMs == 0)
        {
            diagLastLogMs = now;
            return;
        }
        if (now - diagLastLogMs < 15000 || diagTime <= 0f)
        {
            return;
        }
        float t = diagTime;
        string Pct(float v) => ((int)Math.Round(v / t * 100f)).ToString(CultureInfo.InvariantCulture) + "%";
        capi.Logger.Notification(string.Format(CultureInfo.InvariantCulture,
            "[AutoChisel] speed: {0:0} ops/s (limit {1:0}), {2:0.0} blocks/s, {3}/{4} done. Time: at speed limit {5}, waiting on player (cursor/material/chisel) {6}, server lag pause {7}, out of reach {8}, other {9}",
            diagOps / t, opsPerSecond, diagBlocks / t, currentIndex, operationQueue?.Count ?? 0,
            Pct(diagAtLimit), Pct(diagWaitLocal), Pct(diagLag), Pct(diagReach),
            Pct(Math.Max(0f, t - diagAtLimit - diagWaitLocal - diagLag - diagReach))));
        diagLastLogMs = now;
        diagTime = diagAtLimit = diagWaitLocal = diagLag = diagReach = 0f;
        diagOps = diagBlocks = 0;
    }

    /// <summary>
    /// Shared lag guard for breaking and chiselling (same number the ticker shows as "delay"): while the server
    /// has been silent longer than the limit, packets pile up or get lost, so nothing is sent until it answers.
    /// </summary>
    private bool PausedForServerLag(long now)
    {
        if (capi.World is ClientMain cm)
        {
            int lag = (int)(cm.ElapsedMilliseconds - cm.LastReceivedMilliseconds);
            if (lag > ModSettings.Instance.LagPauseMs)
            {
                lastLagMs = now;
                opsBudget = 0f;
                breakBudget = 0f;
                // Waits for the server (chisel block conversion) restart after the spike instead of timing out.
                beWaitSinceMs.Clear();
                SetServerLag(lag);
                return true;
            }
        }
        SetServerLag(0);
        return false;
    }

    private void CheckAndFixPartialBlock(BlockPos pos)
    {
        if (PreserveSurroundings)
        {
            return;
        }
        BlockEntity blockEntity = capi.World.BlockAccessor.GetBlockEntity(pos);
        if (!(blockEntity is BlockEntityMicroBlock blockEntityMicroBlock))
        {
            return;
        }
        blockEntityMicroBlock.ConvertToVoxels(out var voxels, out var _);
        int num = 0;
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    if (voxels[i, j, k])
                    {
                        num++;
                    }
                }
            }
        }
        if (num == 4096)
        {
            return;
        }
        IReadOnlyDictionary<BlockPos, VoxelBlockData> voxelBlocks = myVox.GetVoxelBlocksReadOnly();
        if (!voxelBlocks.TryGetValue(pos, out var value))
        {
            return;
        }
        bool[,,] array = new bool[16, 16, 16];
        bool[,,] array2 = new bool[16, 16, 16];
        int num2 = 0;
        int num3 = 0;
        for (int l = 0; l < 16; l++)
        {
            for (int m = 0; m < 16; m++)
            {
                for (int n = 0; n < 16; n++)
                {
                    bool flag = voxels[l, m, n];
                    bool flag2 = value.Voxels[l, m, n];
                    if (flag2 && !flag)
                    {
                        array[l, m, n] = true;
                        num2++;
                    }
                    if (!flag2 && flag)
                    {
                        array2[l, m, n] = true;
                        num3++;
                    }
                }
            }
        }
        if (num2 != 0 || num3 != 0)
        {
            List<ChiselOperation> ops = new List<ChiselOperation>();
            int[] init = new int[4096];
            int[] target = new int[4096];
            for (int x = 0; x < 16; x++)
                for (int y = 0; y < 16; y++)
                    for (int z = 0; z < 16; z++)
                    {
                        int idx = LayeredPlanner.Idx(x, y, z);
                        init[idx] = voxels[x, y, z] ? 0 : LayeredPlanner.Empty;
                        target[idx] = value.Voxels[x, y, z] ? 0 : LayeredPlanner.Empty;
                    }
            ushort[] avail = (blockEntity as BlockEntityChisel)?.AvailMaterialQuantities;
            int slot0Avail = (avail != null && avail.Length > 0 && BlockEntityChisel.ConstrainToAvailableMaterialQuantity) ? avail[0] : int.MaxValue;
            List<LayeredPlanner.Stroke> strokes = LayeredPlanner.Plan(init, target, null, _ => true, _ => slot0Avail);
            if (strokes != null)
            {
                foreach (LayeredPlanner.Stroke s in strokes)
                {
                    ops.Add(new ChiselOperation(pos, s.X, s.Y, s.Z, s.Size, s.IsRemove, 0));
                }
            }
            else
            {
                if (num2 > 0)
                {
                    GenerateHierarchicalOps(pos, array, num2, isRemove: false, ops, 0);
                }
                if (num3 > 0)
                {
                    GenerateHierarchicalOps(pos, array2, num3, isRemove: true, ops, 0);
                }
            }
            ops = VerifyOrFallback(voxels, value, ops, pos);
            int num4;
            for (num4 = currentIndex; num4 < operationQueue.Count && operationQueue[num4].Block.Equals(pos); num4++)
            {
            }
            operationQueue.RemoveRange(currentIndex, num4 - currentIndex);
            operationQueue.InsertRange(currentIndex, ops);
        }
    }

    private static List<ChiselOperation> VerifyOrFallback(BoolArray16x16x16 currentVoxels, VoxelBlockData goalData, List<ChiselOperation> ops, BlockPos pos)
    {
        bool[,,] array = new bool[16, 16, 16];
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    array[i, j, k] = currentVoxels[i, j, k];
                }
            }
        }
        foreach (ChiselOperation op in ops)
        {
            for (int l = 0; l < op.BrushSize; l++)
            {
                for (int m = 0; m < op.BrushSize; m++)
                {
                    for (int n = 0; n < op.BrushSize; n++)
                    {
                        int num = op.X + l;
                        int num2 = op.Y + m;
                        int num3 = op.Z + n;
                        if (num < 16 && num2 < 16 && num3 < 16)
                        {
                            array[num, num2, num3] = !op.IsRemove;
                        }
                    }
                }
            }
        }
        bool flag = true;
        for (int num4 = 0; num4 < 16 && flag; num4++)
        {
            for (int num5 = 0; num5 < 16 && flag; num5++)
            {
                for (int num6 = 0; num6 < 16 && flag; num6++)
                {
                    if (array[num4, num5, num6] != goalData.Voxels[num4, num5, num6])
                    {
                        flag = false;
                    }
                }
            }
        }
        if (flag)
        {
            return ops;
        }
        List<ChiselOperation> list = new List<ChiselOperation>();
        for (int num7 = 0; num7 < 16; num7++)
        {
            for (int num8 = 0; num8 < 16; num8++)
            {
                for (int num9 = 0; num9 < 16; num9++)
                {
                    bool flag2 = currentVoxels[num7, num8, num9];
                    if (goalData.Voxels[num7, num8, num9] && !flag2)
                    {
                        list.Add(new ChiselOperation(pos, num7, num8, num9, 1, isRemove: false, 0));
                    }
                }
            }
        }
        for (int num10 = 0; num10 < 16; num10++)
        {
            for (int num11 = 0; num11 < 16; num11++)
            {
                for (int num12 = 0; num12 < 16; num12++)
                {
                    bool flag3 = currentVoxels[num10, num11, num12];
                    bool flag4 = goalData.Voxels[num10, num11, num12];
                    if (!flag4 && flag3)
                    {
                        list.Add(new ChiselOperation(pos, num10, num11, num12, 1, isRemove: true, 0));
                    }
                }
            }
        }
        return list;
    }

    private static void GenerateHierarchicalOps(BlockPos blockPos, bool[,,] targets, int totalTargets, bool isRemove, List<ChiselOperation> ops, byte paletteIdx = 0)
    {
        bool[,,] array = new bool[16, 16, 16];
        int[] brushSizes = VoxelConstants.BrushSizes;
        int[] array2 = brushSizes;
        int[] array3 = array2;
        foreach (int num in array3)
        {
            int num2 = num * num * num;
            for (int j = 0; j < 16; j += num)
            {
                for (int k = 0; k < 16; k += num)
                {
                    for (int l = 0; l < 16; l += num)
                    {
                        bool flag = true;
                        for (int m = 0; m < num && flag; m++)
                        {
                            for (int n = 0; n < num && flag; n++)
                            {
                                for (int num3 = 0; num3 < num && flag; num3++)
                                {
                                    if (!targets[j + m, k + n, l + num3])
                                    {
                                        flag = false;
                                    }
                                }
                            }
                        }
                        if (!flag)
                        {
                            continue;
                        }
                        bool flag2 = false;
                        for (int num4 = 0; num4 < num; num4++)
                        {
                            if (flag2)
                            {
                                break;
                            }
                            for (int num5 = 0; num5 < num; num5++)
                            {
                                if (flag2)
                                {
                                    break;
                                }
                                for (int num6 = 0; num6 < num; num6++)
                                {
                                    if (flag2)
                                    {
                                        break;
                                    }
                                    if (!array[j + num4, k + num5, l + num6])
                                    {
                                        flag2 = true;
                                    }
                                }
                            }
                        }
                        if (!flag2)
                        {
                            continue;
                        }
                        ops.Add(new ChiselOperation(blockPos, j, k, l, num, isRemove, paletteIdx));
                        for (int num7 = 0; num7 < num; num7++)
                        {
                            for (int num8 = 0; num8 < num; num8++)
                            {
                                for (int num9 = 0; num9 < num; num9++)
                                {
                                    array[j + num7, k + num8, l + num9] = true;
                                }
                            }
                        }
                    }
                }
            }
        }
        for (int num10 = 0; num10 < 16; num10++)
        {
            for (int num11 = 0; num11 < 16; num11++)
            {
                for (int num12 = 0; num12 < 16; num12++)
                {
                    if (targets[num10, num11, num12] && !array[num10, num11, num12])
                    {
                        ops.Add(new ChiselOperation(blockPos, num10, num11, num12, 1, isRemove, paletteIdx));
                    }
                }
            }
        }
    }

    private void FinishChiseling()
    {
        if (!paused)
        {
            capi.World.UnregisterGameTickListener(tickerID);
            tickerID = 0L;
            settlePolls = 0;
            lastSettleGap = int.MaxValue;
            settleNoDropStreak = 0;
            if (verifyScope == null)
            {
                verifyScope = new HashSet<BlockPos>(touchedBlocks);
            }
            verifying = true;
            this.OnProgressChanged?.Invoke(ProgressPercent);
            int millisecondDelay = (capi.IsSinglePlayer ? 300 : 1500);
            settleCallbackId = capi.World.RegisterCallback(delegate
            {
                SettleTick();
            }, millisecondDelay);
        }
    }

    private void SettleTick()
    {
        settleCallbackId = 0L;
        if (!activeChiseling || paused)
        {
            return;
        }
        settlePolls++;
        // Compares the real blocks with the model on all cores; the last scan's fixes are what gets sent.
        BuildCorrectiveOpsAsync(delegate (List<ChiselOperation> list, HashSet<BlockPos> reinit)
        {
            int num = list.Count;
            this.OnVerificationStatusChanged?.Invoke(0, num);
            if (num == 0)
            {
                FinalizeComplete();
                return;
            }
            NarrowScopeTo(list);
            if (num < lastSettleGap)
            {
                settleNoDropStreak = 0;
            }
            else
            {
                settleNoDropStreak++;
            }
            lastSettleGap = num;
            if (settleNoDropStreak < 3 && settlePolls < 1200)
            {
                int millisecondDelay = (capi.IsSinglePlayer ? 700 : 1500);
                settleCallbackId = capi.World.RegisterCallback(delegate
                {
                    SettleTick();
                }, millisecondDelay);
            }
            else
            {
                // The world stopped changing: correct what is still off, using the scan we just did.
                RunVerificationPass(list, reinit);
            }
        });
    }

    /// <summary>Model blocks that are still not chisel blocks after the last scan (the server refused them).</summary>
    private void ReportUnconvertedBlocks()
    {
        List<BlockPos> stuck = new List<BlockPos>();
        List<BlockPos> empty = new List<BlockPos>();
        foreach (BlockPos pos in lastScanNotChiselled)
        {
            Block block = capi.World.BlockAccessor.GetBlock(pos);
            if (block != null && block.BlockId != 0 && !(capi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityMicroBlock))
            {
                stuck.Add(pos);
            }
            else if ((block == null || block.BlockId == 0) && !SkipPositionsContains(pos))
            {
                empty.Add(pos);
            }
        }
        if (empty.Count > 0)
        {
            // The verification only compares chisel blocks; a position that ended up as air is said here.
            BlockPos e = empty[0];
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("{0} model positions are empty (no block to chisel, or it vanished while cutting), e.g. at {1}, {2}, {3}.", "{0} позиций модели пустые (не было блока или он исчез при вырезании), например {1}, {2}, {3}."), empty.Count, e.X, e.Y, e.Z));
            capi.Logger.Warning($"[AutoChisel] {empty.Count} model positions are air after chiselling: " + string.Join("; ", empty.Take(20)) + (empty.Count > 20 ? " …" : ""));
        }
        if (PartialUnplannable > 0)
        {
            capi.Logger.Warning($"[AutoChisel] {PartialUnplannable} slabs/stairs were left uncut: the model has nothing inside their half.");
            PartialUnplannable = 0;
        }
        if (refusedBlocks.Count > 0)
        {
            KeyValuePair<BlockPos, string> r = refusedBlocks.First();
            string names = string.Join(", ", refusedBlocks.Values.Distinct().Take(3));
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L(
                "{0} blocks were skipped: what stands there can't be chiselled, or the place is protected ({1}), e.g. at {2}, {3}, {4}. Replace them with chisellable blocks and press Start again.",
                "Пропущено блоков: {0} — там стоит то, что нельзя чизлить, или место защищено ({1}), например {2}, {3}, {4}. Замените их на обычные блоки и нажмите Старт ещё раз."), refusedBlocks.Count, names, r.Key.X, r.Key.Y, r.Key.Z));
            capi.Logger.Warning($"[AutoChisel] {refusedBlocks.Count} blocks can't be chiselled: " + string.Join("; ", refusedBlocks.Take(20).Select(b => b.Value + " " + b.Key)));
            stuck.RemoveAll(refusedBlocks.ContainsKey);
        }
        if (stuck.Count == 0)
        {
            return;
        }
        BlockPos first = stuck[0];
        capi.ShowChatMessage(string.Format(Lang.T("[Auto Chisel 2] {0} blocks could not be chiselled (the server refused them), e.g. at {1}, {2}, {3}."), stuck.Count, first.X, first.Y, first.Z));
        capi.Logger.Warning($"[AutoChisel] {stuck.Count} blocks never became chisel blocks: " + string.Join("; ", stuck.Take(20)) + (stuck.Count > 20 ? " …" : ""));
    }

    private void FinalizeComplete()
    {
        ReportUnconvertedBlocks();
        RockGuard.ClearWarning();
        lastScanNotChiselled.Clear();
        verifying = false;
        activeChiseling = false;
        DeleteProgressFile();
        carveMonoMapping = null;
        verificationAttempts = 0;
        lastVerifyGapCount = int.MaxValue;
        verifyScope = null;
        this.OnCompleted?.Invoke();
    }

    private void RunVerificationPass(List<ChiselOperation> list, HashSet<BlockPos> reinit)
    {
        if (paused)
        {
            return;
        }
        verificationAttempts++;
        if (verifyScope == null)
        {
            verifyScope = new HashSet<BlockPos>(touchedBlocks);
        }
        needsMaterialReinit.Clear();
        needsMaterialReinit.UnionWith(reinit);
        int count = list.Count;
        this.OnVerificationStatusChanged?.Invoke(verificationAttempts, count);
        int num = 0;
        // Measured against the whole run, not the narrowed scope: a few badly-off blocks are not "unreliable".
        IEnumerable<BlockPos> sumScope = (touchedBlocks != null && touchedBlocks.Count > 0) ? touchedBlocks : verifyScope;
        if (goalBlocksCache != null && sumScope != null)
        {
            foreach (BlockPos item in sumScope)
            {
                if (goalBlocksCache.TryGetValue(item, out var value) && value != null)
                {
                    num += value.VoxelCount;
                }
            }
        }
        if (num > 0 && count > 500 && (double)count > (double)num * 0.7)
        {
            capi.Logger.Notification($"[autochisel] verification gap {count} vs {num} goal " + "voxels is implausibly large — comparison unreliable, skipping corrective pass (model left as the main run produced it).");
            FinalizeComplete();
            return;
        }
        bool flag = count < lastVerifyGapCount;
        bool flag2 = list.Count > 0 && verificationAttempts < 8 && flag;
        int previousGap = lastVerifyGapCount;
        lastVerifyGapCount = count;
        LogVerifyDiagnostics(list, reinit);
        if (!flag2)
        {
            capi.Logger.Notification($"[AutoChisel] verification pass {verificationAttempts}: {count} ops still to fix (previous pass {(previousGap == int.MaxValue ? "-" : previousGap.ToString())}) — " + (flag ? "pass limit reached" : "the last fixes changed nothing") + ", finishing.");
            FinalizeComplete();
            return;
        }
        capi.Logger.Notification($"[AutoChisel] verification pass {verificationAttempts}: sending {count} fixes in {list.Select(o => o.Block).Distinct().Count()} blocks.");
        HashSet<BlockPos> hashSet = new HashSet<BlockPos>();
        foreach (ChiselOperation item2 in list)
        {
            hashSet.Add(item2.Block);
        }
        verifyScope = hashSet;
        verifying = false;
        operationQueue = list;
        currentIndex = 0;
        breakIndex = 0;
        isBreakingPhase = false;
        BuildAnchorQueue(null);
        lastChiseledBlock = null;
        lastToolMode = -1;
        // Every block that gets fixes re-checks its materials: a missing one is added again, and one whose quota
        // ran short ("out of material" on the server) is topped up.
        foreach (BlockPos item3 in hashSet)
        {
            materialsInitialized.Remove(item3);
            materialsSentMs.Remove(item3);
        }
        BuildPaletteToMaterialIdxMap();
        StartPhaseClock();
        int millisecondInterval = (capi.IsSinglePlayer ? 25 : 100);
        tickerID = capi.World.RegisterGameTickListener(ProcessTick, millisecondInterval);
    }

    /// <summary>What a block holds right now, copied on the main thread so it can be compared off it.</summary>
    private sealed class BlockSnapshot
    {
        public BlockPos Pos;

        public VoxelBlockData Goal;

        public uint[] Cuboids;

        public int[] BlockIds;

        public ushort[] Avail;
    }

    // Drops a scan's result when the run was stopped, paused or restarted while it was computing.
    private readonly JobToken verifyJob = new JobToken();

    /// <summary>Copies the real blocks in scope (main thread only, the world is not safe to read from other threads).</summary>
    private List<BlockSnapshot> TakeSnapshots()
    {
        RefreshCarriedExact();
        List<BlockSnapshot> snaps = new List<BlockSnapshot>();
        lastScanNotChiselled.Clear();
        IReadOnlyDictionary<BlockPos, VoxelBlockData> dictionary = myVox?.GetVoxelBlocksReadOnly();
        if (dictionary == null)
        {
            return snaps;
        }
        foreach (BlockPos item in verifyScope ?? (IEnumerable<BlockPos>)dictionary.Keys)
        {
            if (!InPart(item) || !dictionary.TryGetValue(item, out var value))
            {
                continue;
            }
            BlockSnapshot snap = (capi.World.BlockAccessor.GetBlockEntity(item) is BlockEntityMicroBlock be) ? SnapshotBlock(item, value, be) : null;
            if (snap != null)
            {
                snaps.Add(snap);
            }
            else
            {
                lastScanNotChiselled.Add(item);
            }
        }
        return snaps;
    }

    /// <summary>
    /// Logs what is wrong in the blocks with the most fixes, so a pass that changes nothing can be explained:
    /// materials in the block, missing/extra/wrong-material voxels with one example, and where the first fix goes.
    /// </summary>
    private void LogVerifyDiagnostics(List<ChiselOperation> list, HashSet<BlockPos> reinit)
    {
        try
        {
            IReadOnlyDictionary<BlockPos, VoxelBlockData> goals = myVox?.GetVoxelBlocksReadOnly();
            if (goals == null || list.Count == 0)
            {
                return;
            }
            capi.Logger.Notification($"[AutoChisel] verify diag: constrain material quantity = {BlockEntityChisel.ConstrainToAvailableMaterialQuantity}, preserve surroundings = {PreserveSurroundings}");
            foreach (IGrouping<BlockPos, ChiselOperation> g in list.GroupBy(o => o.Block).OrderByDescending(g => g.Count()).Take(3))
            {
                BlockPos pos = g.Key;
                BlockEntity be = capi.World.BlockAccessor.GetBlockEntity(pos);
                BlockEntityMicroBlock mb = be as BlockEntityMicroBlock;
                int[] ids = mb?.BlockIds;
                ushort[] avail = (be as BlockEntityChisel)?.AvailMaterialQuantities;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append($"[AutoChisel] verify diag {pos}: {be?.GetType().Name ?? "no block entity"}, {g.Count(o => !o.IsRemove)} adds / {g.Count(o => o.IsRemove)} removes, material re-add={reinit.Contains(pos)}, materials sent={materialsInitialized.Contains(pos)}. Materials:");
                if (ids != null)
                {
                    for (int i = 0; i < ids.Length; i++)
                    {
                        string avl = (avail != null && i < avail.Length) ? avail[i].ToString() : "?";
                        sb.Append($" [{i}] {capi.World.GetBlock(ids[i])?.Code?.ToShortString() ?? ids[i].ToString()} (avail {avl})");
                    }
                }
                if (mb?.VoxelCuboids != null && goals.TryGetValue(pos, out VoxelBlockData goal))
                {
                    DecodeCuboids(mb.VoxelCuboids.ToArray(), out bool[,,] have, out byte[,,] mats);
                    blockPaletteToMatIdx.TryGetValue(pos, out Dictionary<byte, byte> map);
                    GoalSlotCache cache = new GoalSlotCache(this, ActiveMapping, (map != null && map.Count > 0) ? new HashSet<byte>(map.Keys) : null, myVox.Palette, map, ids);
                    bool preserve = PreserveSurroundings && !overlayCarvedBlocks.Contains(pos);
                    int missing = 0, extra = 0, wrongMat = 0;
                    string sample = null;
                    for (int x = 0; x < 16; x++)
                    {
                        for (int y = 0; y < 16; y++)
                        {
                            for (int z = 0; z < 16; z++)
                            {
                                bool want = goal.Voxels[x, y, z];
                                if (!want)
                                {
                                    if (have[x, y, z] && !preserve) extra++;
                                    continue;
                                }
                                if (!have[x, y, z])
                                {
                                    missing++;
                                    continue;
                                }
                                byte b = goal.MaterialIndex[x, y, z];
                                cache.Resolve(b);
                                int exp = !cache.Registered[b] ? -2 : ((ids != null && cache.Slot[b] < ids.Length) ? ids[cache.Slot[b]] : -1);
                                byte m = mats[x, y, z];
                                int cur = (ids != null && m < ids.Length) ? ids[m] : -1;
                                if (cur != exp)
                                {
                                    wrongMat++;
                                    if (sample == null)
                                    {
                                        AssetLocation wantLoc = null;
                                        ActiveMapping?.TryGet(cache.B2[b], out wantLoc);
                                        sample = $"voxel {x},{y},{z}: model palette {b}->{cache.B2[b]} wants {wantLoc?.ToShortString() ?? "?"} (slot {cache.Slot[b]}, in block={cache.Registered[b]}), block has slot {m} = {capi.World.GetBlock(cur)?.Code?.ToShortString() ?? cur.ToString()}";
                                    }
                                }
                            }
                        }
                    }
                    sb.Append($". Wrong voxels: missing {missing}, extra {extra}, wrong material {wrongMat}");
                    if (sample != null)
                    {
                        sb.Append($", e.g. {sample}");
                    }
                }
                ChiselOperation op = g.Any(o => !o.IsRemove) ? g.First(o => !o.IsRemove) : g.First();
                sb.Append($". First fix: {(op.IsRemove ? "remove" : "add")} at {op.X},{op.Y},{op.Z} size {op.BrushSize}, palette {op.PaletteIdx} -> slot {(op.IsRemove ? "-" : ResolveAddMatIdx(op).ToString())}");
                capi.Logger.Notification(sb.ToString());
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Warning("[AutoChisel] verify diagnostics failed: " + ex.Message);
        }
    }

    // Blocks the last scan could not compare (not a chisel block yet); they stay in scope for the next one.
    private readonly List<BlockPos> lastScanNotChiselled = new List<BlockPos>();

    /// <summary>After a scan only the blocks that still differ (or could not be compared) are scanned again.</summary>
    private void NarrowScopeTo(List<ChiselOperation> list)
    {
        HashSet<BlockPos> scope = new HashSet<BlockPos>(lastScanNotChiselled);
        foreach (ChiselOperation op in list)
        {
            scope.Add(op.Block);
        }
        verifyScope = scope;
    }

    // Verification scan progress: blocks compared so far (written by the worker threads) out of the total.
    private int scanDone;

    private int scanTotal;

    private long scanTickerId;

    private long scanStartedMs;

    /// <summary>Shows the scan's percent on the progress bar while it runs.</summary>
    private void StartScanProgress(int total)
    {
        StopScanProgress();
        scanTotal = total;
        scanStartedMs = capi.ElapsedMilliseconds;
        Volatile.Write(ref scanDone, 0);
        this.OnProgressChanged?.Invoke(ProgressPercent);
        scanTickerId = capi.World.RegisterGameTickListener(delegate
        {
            this.OnProgressChanged?.Invoke(ProgressPercent);
        }, 250);
    }

    private void StopScanProgress()
    {
        scanTotal = 0;
        if (scanTickerId != 0)
        {
            capi.World.UnregisterGameTickListener(scanTickerId);
            scanTickerId = 0L;
            if (activeChiseling && !paused)
            {
                this.OnProgressChanged?.Invoke(ProgressPercent);
            }
        }
    }

    /// <summary>
    /// Compares every block in scope with the model. Big models have tens of thousands of blocks, so only the
    /// copy of the block data runs on the main thread; unpacking and planning run on all cores in the background,
    /// and <paramref name="onDone"/> gets the corrective ops (and blocks whose materials must be re-sent) back on
    /// the main thread.
    /// </summary>
    private void BuildCorrectiveOpsAsync(Action<List<ChiselOperation>, HashSet<BlockPos>> onDone)
    {
        if (myVox?.GetVoxelBlocksReadOnly() == null)
        {
            onDone(new List<ChiselOperation>(), new HashSet<BlockPos>());
            return;
        }
        byte[][] palette = myVox?.Palette;
        List<BlockSnapshot> snaps = TakeSnapshots();
        int version = verifyJob.Next();
        StartScanProgress(snaps.Count);
        long scanStartMs = capi.ElapsedMilliseconds;
        BackgroundWork.Run(capi, delegate
        {
            List<ChiselOperation>[] perBlock = new List<ChiselOperation>[snaps.Count];
            bool[] reinitPer = new bool[snaps.Count];
            Parallel.For(0, snaps.Count, delegate (int i)
            {
                List<ChiselOperation> ops = new List<ChiselOperation>();
                reinitPer[i] = DiffSnapshot(snaps[i], palette, ops);
                perBlock[i] = ops;
                Interlocked.Increment(ref scanDone);
            });
            List<ChiselOperation> list = new List<ChiselOperation>();
            HashSet<BlockPos> reinit = new HashSet<BlockPos>();
            for (int i = 0; i < snaps.Count; i++)
            {
                list.AddRange(perBlock[i]);
                if (reinitPer[i])
                {
                    reinit.Add(snaps[i].Pos);
                }
            }
            return (list, reinit);
        }, delegate ((List<ChiselOperation> list, HashSet<BlockPos> reinit) res)
        {
            if (!verifyJob.IsCurrent(version))
            {
                return;
            }
            StopScanProgress();
            capi.Logger.Notification($"[AutoChisel] verification scan: {snaps.Count} blocks, {res.list.Count} ops to fix, {capi.ElapsedMilliseconds - scanStartMs} ms");
            if (!activeChiseling || paused)
            {
                return;
            }
            onDone(res.list, res.reinit);
        }, delegate
        {
            if (!verifyJob.IsCurrent(version))
            {
                return;
            }
            StopScanProgress();
            if (activeChiseling && !paused)
            {
                // The scan itself failed: leave the model as the main run produced it.
                FinalizeComplete();
            }
        });
    }

    private static BlockSnapshot SnapshotBlock(BlockPos pos, VoxelBlockData goal, BlockEntityMicroBlock be)
    {
        if (be?.VoxelCuboids == null)
        {
            return null;
        }
        return new BlockSnapshot
        {
            Pos = pos,
            Goal = goal,
            Cuboids = be.VoxelCuboids.ToArray(),
            BlockIds = (int[])be.BlockIds?.Clone(),
            Avail = (ushort[])(be as BlockEntityChisel)?.AvailMaterialQuantities?.Clone()
        };
    }

    /// <summary>Unpacks a chisel block's cuboid list (upper bounds are exclusive).</summary>
    private static void DecodeCuboids(uint[] cuboids, out bool[,,] voxels, out byte[,,] materials)
    {
        voxels = new bool[16, 16, 16];
        materials = new byte[16, 16, 16];
        foreach (uint c in cuboids)
        {
            BlockEntityMicroBlock.FromUint(c, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1, out int material);
            for (int x = x0; x < x1 && x < 16; x++)
            {
                for (int y = y0; y < y1 && y < 16; y++)
                {
                    for (int z = z0; z < z1 && z < 16; z++)
                    {
                        voxels[x, y, z] = true;
                        materials[x, y, z] = (byte)material;
                    }
                }
            }
        }
    }

    /// <summary>Main-thread variant (resume): diff one block right away.</summary>
    private void AppendDiffOpsForBlock(BlockPos blockPos, VoxelBlockData goalData, BlockEntityMicroBlock be, byte[][] palette, List<ChiselOperation> ops)
    {
        BlockSnapshot snap = SnapshotBlock(blockPos, goalData, be);
        if (snap != null && DiffSnapshot(snap, palette, ops))
        {
            needsMaterialReinit.Add(blockPos);
        }
    }

    /// <summary>
    /// Ops that turn the block from what it holds into the model. Safe off the main thread: it only reads the
    /// snapshot, the model and maps that do not change while it runs. True = a needed material is not in the block yet.
    /// </summary>
    private bool DiffSnapshot(BlockSnapshot snap, byte[][] palette, List<ChiselOperation> ops)
    {
        BlockPos blockPos = snap.Pos;
        VoxelBlockData goalData = snap.Goal;
        DecodeCuboids(snap.Cuboids, out bool[,,] voxels, out byte[,,] materials);
        if (materials != null && standInSlots.TryGetValue(blockPos, out (byte Slot, byte For) standIn))
        {
            // The other turn put in for want of the right one is as good as it gets: not a wrong material.
            for (int x = 0; x < 16; x++)
            {
                for (int y = 0; y < 16; y++)
                {
                    for (int z = 0; z < 16; z++)
                    {
                        if (voxels[x, y, z] && materials[x, y, z] == standIn.Slot)
                        {
                            materials[x, y, z] = standIn.For;
                        }
                    }
                }
            }
        }
        // Read-only here: nothing writes this map while a scan runs (the conveyor ticker is stopped).
        blockPaletteToMatIdx.TryGetValue(blockPos, out Dictionary<byte, byte> value);
        HashSet<byte> hashSet = null;
        if (value != null && value.Count > 0)
        {
            hashSet = new HashSet<byte>(value.Keys);
        }
        int[] blockIds = snap.BlockIds;
        GoalSlotCache cache = new GoalSlotCache(this, ActiveMapping, hashSet, palette, value, blockIds);
        if (TryLayeredDiff(blockPos, goalData, snap.Avail, voxels, materials, cache, blockIds, ops, out bool needsMaterial))
        {
            return needsMaterial;
        }
        Interlocked.Increment(ref diffPerVoxelBlocks);
        bool reinit = false;
        bool[,,] array = new bool[16, 16, 16];
        int num = 0;
        List<ChiselOperation> list = new List<ChiselOperation>();
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    bool flag = goalData.Voxels[i, j, k];
                    bool flag2 = voxels[i, j, k];
                    if (PreserveSurroundings && !overlayCarvedBlocks.Contains(blockPos) && !flag)
                    {
                        continue;
                    }
                    if (flag)
                    {
                        byte b = goalData.MaterialIndex[i, j, k];
                        cache.Resolve(b);
                        byte b2 = cache.B2[b];
                        bool registered = cache.Registered[b];
                        byte b3 = cache.Slot[b];
                        bool wrong;
                        if (!registered)
                        {
                            reinit = true;
                            wrong = true;
                        }
                        else
                        {
                            byte b4 = ((flag2 && materials != null) ? materials[i, j, k] : byte.MaxValue);
                            int num2 = ((blockIds != null && b3 >= 0 && b3 < blockIds.Length) ? blockIds[b3] : (-1));
                            int num3 = ((flag2 && blockIds != null && b4 >= 0 && b4 < blockIds.Length) ? blockIds[b4] : (-1));
                            wrong = !flag2 || num3 != num2;
                        }
                        if (wrong)
                        {
                            // "Add" overwrites whatever material the voxel has, so no remove is needed first.
                            list.Add(new ChiselOperation(blockPos, i, j, k, 1, isRemove: false, b2));
                        }
                    }
                    else if (flag2)
                    {
                        array[i, j, k] = true;
                        num++;
                    }
                }
            }
        }
        ops.AddRange(list);
        if (num > 0)
        {
            GenerateHierarchicalOps(blockPos, array, num, isRemove: true, ops, 0);
        }
        return reinit;
    }

    /// <summary>
    /// Layered plan for a block that is already a chisel block (resume, corrective passes). Works on material
    /// slots, so restoring kept voxels and checking the quota use what the block really holds.
    /// A material the block doesn't hold yet gets a class of its own: EnsureMaterialsForBlock adds it before
    /// the block's first op, and ResolveAddMatIdx finds its slot when the op is sent.
    /// False means "use the old per-voxel diff" (no safe plan, too many materials, etc).
    /// needsMaterial: the plan uses a material that still has to be added to the block.
    /// </summary>
    private bool TryLayeredDiff(BlockPos blockPos, VoxelBlockData goalData, ushort[] avail, bool[,,] voxels, byte[,,] materials, GoalSlotCache cache, int[] blockIds, List<ChiselOperation> ops, out bool needsMaterial)
    {
        needsMaterial = false;
        if (materials == null || blockIds == null || blockIds.Length == 0)
        {
            return false;
        }
        // Materials still to be added: block id → class (above every real slot).
        const int NewClassBase = 1000;
        var newClass = new Dictionary<int, int>();
        // Two slots holding the same block count as one material.
        int Canon(int slot)
        {
            if (slot < 0 || slot >= blockIds.Length) return slot;
            for (int j = 0; j < slot; j++)
            {
                if (blockIds[j] == blockIds[slot]) return j;
            }
            return slot;
        }
        bool preserve = PreserveSurroundings && !overlayCarvedBlocks.Contains(blockPos);
        int[] init = new int[4096];
        int[] target = new int[4096];
        bool[] keep = preserve ? new bool[4096] : null;
        var rep = new Dictionary<int, byte>();   // slot → a palette index that ResolveAddMatIdx turns into that slot
        bool differs = false;
        for (int i = 0; i < 16; i++)
        {
            for (int j = 0; j < 16; j++)
            {
                for (int k = 0; k < 16; k++)
                {
                    int idx = LayeredPlanner.Idx(i, j, k);
                    init[idx] = voxels[i, j, k] ? Canon(materials[i, j, k]) : LayeredPlanner.Empty;
                    if (goalData.Voxels[i, j, k])
                    {
                        byte b = goalData.MaterialIndex[i, j, k];
                        cache.Resolve(b);
                        byte b2 = cache.B2[b];
                        int cls;
                        if (cache.Registered[b])
                        {
                            cls = Canon(cache.Slot[b]);
                        }
                        else
                        {
                            int id = cache.BlockId[b];
                            if (id == 0)
                            {
                                return false;
                            }
                            if (!newClass.TryGetValue(id, out cls))
                            {
                                // A chisel block holds at most 255 materials.
                                if (blockIds.Length + newClass.Count >= 255)
                                {
                                    return false;
                                }
                                cls = NewClassBase + newClass.Count;
                                newClass[id] = cls;
                            }
                            needsMaterial = true;
                        }
                        target[idx] = cls;
                        if (!rep.ContainsKey(cls))
                        {
                            rep[cls] = b2;
                        }
                    }
                    else if (preserve)
                    {
                        target[idx] = init[idx];
                        keep[idx] = true;
                    }
                    else
                    {
                        target[idx] = LayeredPlanner.Empty;
                    }
                    differs |= target[idx] != init[idx];
                }
            }
        }
        if (!differs)
        {
            return true;
        }
        // A newly added material gets a full block of quota (EnsureMaterialsForBlock adds it up to 4096).
        List<LayeredPlanner.Stroke> strokes = LayeredPlanner.Plan(init, target, keep, cls => rep.ContainsKey(cls),
            cls => !BlockEntityChisel.ConstrainToAvailableMaterialQuantity ? int.MaxValue
                : cls >= NewClassBase ? 4096
                : (avail != null && cls >= 0 && cls < avail.Length) ? avail[cls] : int.MaxValue);
        if (strokes == null)
        {
            return false;
        }
        foreach (LayeredPlanner.Stroke s in strokes)
        {
            ops.Add(new ChiselOperation(blockPos, s.X, s.Y, s.Z, s.Size, s.IsRemove, s.IsRemove ? (byte)0 : rep[s.Class]));
        }
        return true;
    }

    /// <summary>
    /// Material slot each model palette index maps to in one block, worked out once per palette index instead of
    /// for every one of the 4096 voxels (each lookup parses an asset code and searches the block's materials).
    /// </summary>
    private sealed class GoalSlotCache
    {
        private readonly ChiselConveyor owner;

        private readonly MaterialMapping mapping;

        private readonly HashSet<byte> allowed;

        private readonly byte[][] palette;

        private readonly Dictionary<byte, byte> blockMap;

        private readonly int[] blockIds;

        private readonly bool[] known = new bool[256];

        public readonly byte[] B2 = new byte[256];

        public readonly byte[] Slot = new byte[256];

        public readonly bool[] Registered = new bool[256];

        // Block the palette index is assigned to; filled only when the block doesn't hold it yet.
        public readonly int[] BlockId = new int[256];

        public GoalSlotCache(ChiselConveyor owner, MaterialMapping mapping, HashSet<byte> allowed, byte[][] palette, Dictionary<byte, byte> blockMap, int[] blockIds)
        {
            this.owner = owner;
            this.mapping = mapping;
            this.allowed = allowed;
            this.palette = palette;
            this.blockMap = blockMap;
            this.blockIds = blockIds;
        }

        public void Resolve(byte b)
        {
            if (known[b])
            {
                return;
            }
            known[b] = true;
            byte b2 = b;
            if (mapping != null && mapping.TryGet(b, out _) && allowed != null && !allowed.Contains(b))
            {
                b2 = NearestAllowedPaletteIdx(b, allowed, palette);
            }
            B2[b] = b2;
            Slot[b] = owner.ExpectedSlotFor(blockMap, b2, blockIds, out bool registered);
            Registered[b] = registered;
            if (!registered && mapping != null && mapping.TryGet(b2, out var loc))
            {
                BlockId[b] = owner.capi.World.GetBlock(loc)?.Id ?? 0;
            }
        }
    }

    private byte ExpectedSlotFor(Dictionary<byte, byte> blockMap, byte goalPalette, int[] blockIds, out bool registered)
    {
        registered = true;
        MaterialMapping activeMapping = ActiveMapping;
        if (activeMapping == null)
        {
            return 0;
        }
        if (!activeMapping.TryGet(goalPalette, out var loc))
        {
            return 0;
        }
        Block block = capi.World.GetBlock(loc);
        if (block == null || block.Id == 0)
        {
            return 0;
        }
        if (blockIds != null)
        {
            if (blockIds.Length != 0 && blockIds[0] == block.Id)
            {
                return 0;
            }
            for (int i = 1; i < blockIds.Length && i < 255; i++)
            {
                if (blockIds[i] == block.Id)
                {
                    return (byte)i;
                }
            }
            bool exactTurn = ModSettings.Instance.ExactMaterialTurn;
            for (int j = 1; j < blockIds.Length && j < 255 && !exactTurn; j++)
            {
                if (blockIds[j] != 0)
                {
                    Block block2 = capi.World.GetBlock(blockIds[j]);
                    if (block2 != null && IsSameBaseDifferentOrientation(block, block2))
                    {
                        return (byte)j;
                    }
                }
            }
            // Survival only: another turn of the block that the conveyor put in for a turn the player doesn't carry.
            bool creativeNow = capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative;
            for (int j = 0; j < blockIds.Length && j < 255 && !exactTurn; j++)
            {
                if (blockIds[j] != 0 && !creativeNow && (IsOtherSlabTurn(block, capi.World.GetBlock(blockIds[j])) || (j > 0 && IsSameFamily(block, capi.World.GetBlock(blockIds[j])))))
                {
                    return (byte)j;
                }
            }
            if (blockIds.Length != 0 && blockIds[0] != 0 && !exactTurn && !creativeNow && BaseTurnWillDo(block, capi.World.GetBlock(blockIds[0])))
            {
                return 0;
            }
        }
        if (blockIds == null && blockMap != null && blockMap.TryGetValue(goalPalette, out var value))
        {
            return value;
        }
        registered = false;
        return 0;
    }

    private void ReportProgress()
    {
        float progressPercent = ProgressPercent;
        int num = (int)progressPercent;
        long now = capi.ElapsedMilliseconds;
        // Whole-percent steps are rare on big models, so the HUD also refreshes once a second.
        if (num != lastReportedProgress || now - lastReportMs >= 1000)
        {
            lastReportedProgress = num;
            lastReportMs = now;
            this.OnProgressChanged?.Invoke(progressPercent);
        }
        // At thousands of ops per second "every 100 ops" meant dozens of file writes a second; every 2 s is enough to resume.
        if (CompletedOperations != lastSavedOps && now - lastSaveMs >= 2000)
        {
            lastSavedOps = CompletedOperations;
            lastSaveMs = now;
            SaveProgress();
        }
    }

    private long lastSaveMs;

    /// <summary>
    /// Finds the rock and ore blocks that this run would make fall (<see cref="FloatingSupport"/>): plain blocks
    /// next to a position that is chiselled or broken, with no neighbour left that holds them. Main thread.
    /// </summary>
    private void BuildAnchorQueue(List<BlockPos> breaks)
    {
        rockGuard ??= new RockGuard(capi);
        rockGuard.Clear();
        if (!FloatingSupport.Enabled(capi))
        {
            return;
        }
        // Positions that get strokes, with their first stroke's place in the queue; positions broken first.
        Dictionary<BlockPos, int> firstOp = new Dictionary<BlockPos, int>();
        if (operationQueue != null)
        {
            BlockPos prev = null;
            for (int i = currentIndex; i < operationQueue.Count; i++)
            {
                BlockPos p = operationQueue[i].Block;
                if (prev == null || !prev.Equals(p))
                {
                    firstOp.TryAdd(p, i);
                    prev = p;
                }
            }
        }
        HashSet<BlockPos> breakSet = new HashSet<BlockPos>();
        if (breaks != null)
        {
            for (int i = breakIndex; i < breaks.Count; i++)
            {
                breakSet.Add(breaks[i]);
            }
        }
        if (firstOp.Count == 0 && breakSet.Count == 0)
        {
            return;
        }
        HashSet<BlockPos> changed = new HashSet<BlockPos>(firstOp.Keys);
        changed.UnionWith(breakSet);
        IBlockAccessor ba = capi.World.BlockAccessor;
        long t0 = capi.ElapsedMilliseconds;
        System.Func<BlockPos, Block> current = (BlockPos p) => ba.GetBlock(p);
        System.Func<BlockPos, bool> unknown = (BlockPos p) => ba.GetChunkAtBlockPos(p) == null;
        // Rock left with nothing solid around once the run is over, then rock that the queue's order would
        // strip of its last hold before its own turn comes.
        List<BlockPos> toConvert = FloatingSupport.AtRisk(changed, current, unknown);
        int anchors = toConvert.Count;
        toConvert.AddRange(FloatingSupport.EndangeredByOrder(firstOp, breakSet, toConvert, current, unknown));
        if (toConvert.Count == 0)
        {
            return;
        }
        rockGuard.Load(toConvert);
        capi.Logger.Notification(string.Format(CultureInfo.InvariantCulture,
            "[AutoChisel] loose rock: {0} blocks would break off ({1} left with nothing solid around, {2} by the order of the strokes): made chisel blocks first ({3} ms), e.g. at {4}.",
            toConvert.Count, anchors, toConvert.Count - anchors, capi.ElapsedMilliseconds - t0, toConvert[0]));
    }

    /// <summary>The guard is through: what it converted needs no conversion again, what it left is said.</summary>
    private void ReportGuardResult()
    {
        foreach (BlockPos p in rockGuard.ConvertedSent)
        {
            confirmedChiselBlocks.Add(p);
        }
        rockGuard.Clear();
    }

    /// <summary>Positions left out of the run: what stands there never becomes a chisel block (block name for the report).</summary>
    private readonly Dictionary<BlockPos, string> refusedBlocks = new Dictionary<BlockPos, string>();

    /// <summary>
    /// The block standing at the position can't be chiselled (a ladder, a machine…): the game's own test, the one the
    /// server uses too. A material sent for such a block makes the server throw, and a dedicated one kicks for it.
    /// </summary>
    private bool CannotChisel(BlockPos pos, Block block)
    {
        if (block is BlockChisel)
        {
            return false;   // its data may still be on the way: ServerHasChiselBlock waits for it
        }
        try
        {
            return !ItemChisel.IsChiselingAllowedFor(capi, pos, block, capi.World.Player);
        }
        catch
        {
            return false;
        }
    }

    private void Refuse(BlockPos pos)
    {
        Block block = capi.World.BlockAccessor.GetBlock(pos);
        refusedBlocks[pos.Copy()] = block is BlockMicroBlock ? Lang.L("empty chisel block", "пустой чизл-блок") : SafeBlockName(block);
        beWaitSinceMs.Remove(pos);
    }

    /// <summary>
    /// The server has a chisel block here, so a material can be added. One without its data has no voxels (the game
    /// shows its material as granite) and makes the server throw as well. Anything else there makes the server throw
    /// (ItemChisel.SetToolMode doesn't check), and a dedicated server kicks the player. In singleplayer nobody is
    /// kicked and the conversion is handled first, so nothing waits. After the time limit the block is given up.
    /// </summary>
    private bool ServerHasChiselBlock(BlockPos pos)
    {
        if (capi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityChisel { BlockIds: { Length: > 0 }, VoxelCuboids: { Count: > 0 } })
        {
            if (beWaitSinceMs.Remove(pos, out long waited))
            {
                Diag("chisel block " + pos + " came from the server after " + (capi.ElapsedMilliseconds - waited) + " ms");
            }
            timeoutsInARow = 0;
            return true;
        }
        if (capi.IsSinglePlayer && !(capi.World.BlockAccessor.GetBlock(pos) is BlockMicroBlock))
        {
            return true;
        }
        long now = capi.ElapsedMilliseconds;
        if (!beWaitSinceMs.TryGetValue(pos, out long since))
        {
            beWaitSinceMs[pos.Copy()] = now;
            ConvertAhead(now);
        }
        // After two refusals in a row (somebody's claim) the next ones are not waited for that long.
        else if (now - Math.Max(since, lastLagMs) > (timeoutsInARow >= 2 ? 1500L : capi.IsSinglePlayer ? 4000L : 8000L))
        {
            timeoutsInARow++;
            Refuse(pos);
        }
        return false;
    }

    private int timeoutsInARow;

    private const int MaxBlocksAhead = 64;

    private List<ChiselOperation> aheadQueue;

    private int aheadIndex;

    /// <summary>
    /// On a server the blocks of about the next second of work are turned into chisel blocks in advance, so that each
    /// is confirmed by the time its turn comes and only the first one waits for the round trip.
    /// </summary>
    private void ConvertAhead(long now)
    {
        if (!ReferenceEquals(aheadQueue, operationQueue) || aheadIndex < currentIndex || aheadIndex > operationQueue.Count)
        {
            aheadQueue = operationQueue;
            aheadIndex = currentIndex;
        }
        int end = (int)Math.Min(operationQueue.Count, currentIndex + Math.Max(256L, (long)opsPerSecond));
        BlockPos last = null;
        for (int sent = 0; aheadIndex < end && sent < MaxBlocksAhead; aheadIndex++)
        {
            BlockPos pos = operationQueue[aheadIndex].Block;
            if (last != null && pos.Equals(last))
            {
                continue;
            }
            last = pos;
            if (confirmedChiselBlocks.Contains(pos) || refusedBlocks.ContainsKey(pos))
            {
                continue;
            }
            Block block = capi.World.BlockAccessor.GetBlock(pos);
            if (block == null || block.Id == 0 || block is BlockMicroBlock
                || !IsBlockInReach(pos, ServerReach.ChiselOpSlack(capi, pos)) || CannotChisel(pos, block))
            {
                continue;
            }
            EnsureChiselBlock(pos);
            beWaitSinceMs[pos.Copy()] = now;
            sent++;
        }
    }

    private void EnsureChiselBlock(BlockPos pos)
    {
        if (confirmedChiselBlocks.Contains(pos))
        {
            return;
        }
        BlockEntity blockEntity = capi.World.BlockAccessor.GetBlockEntity(pos);
        if (blockEntity is BlockEntityChisel)
        {
            confirmedChiselBlocks.Add(pos);
            return;
        }
        Block block = capi.World.BlockAccessor.GetBlock(pos);
        if (block != null && block.Id != 0)
        {
            BlockSelection blockSel = new BlockSelection(pos, BlockFacing.NORTH, block);
            (capi.World as ClientMain)?.SendHandInteraction(2, blockSel, null, EnumHandInteract.HeldItemInteract, EnumHandInteractNw.StartHeldItemUse, firstEvent: true);
            pendingConversions.Enqueue((pos, capi.ElapsedMilliseconds));
        }
        confirmedChiselBlocks.Add(pos);
    }

    /// <summary>
    /// A block on the cursor: for the server a tool mode packet then means "add this material", so nothing is sent
    /// until it is put away.
    /// </summary>
    private bool CursorHoldsBlock()
    {
        ItemSlot cursor = capi.World.Player.InventoryManager?.MouseItemSlot;
        if (cursor?.Itemstack?.Block == null)
        {
            SetMouseBusy(busy: false);
            return false;
        }
        if (capi.World.Player.WorldData?.CurrentGameMode == EnumGameMode.Creative
            && capi.World.Player.InventoryManager.GetOwnInventory("mouse") is InventoryBase mouse)
        {
            DiscardMouseSlotViaCreativeBlackHole(mouse, cursor);
            return true;
        }
        SetMouseBusy(busy: true);
        return true;
    }

    private void EnsureToolMode(int toolMode, BlockPos pos)
    {
        ItemSlot itemSlot = capi.World.Player.InventoryManager?.ActiveHotbarSlot;
        if (itemSlot?.Itemstack?.Collectible == null)
        {
            return;
        }
        if (toolMode == lastToolMode)
        {
            int num = itemSlot.Itemstack.Attributes?.GetInt("toolMode", toolMode) ?? toolMode;
            if (num == toolMode)
            {
                return;
            }
        }
        Block block = capi.World.BlockAccessor.GetBlock(pos);
        BlockSelection blockSel = new BlockSelection(pos, BlockFacing.NORTH, block);
        SetToolMode(toolMode, blockSel);
        lastToolMode = toolMode;
    }

    private void SendChiselPacket(BlockPos pos, int x, int y, int z, bool isRemove, int brushSize, byte materialIdx = 1)
    {
        int value = x;
        int num;
        if (isRemove)
        {
            num = 3;
        }
        else
        {
            num = 1;
            value = x - brushSize;
        }
        byte[] data;
        using (MemoryStream memoryStream = new MemoryStream())
        {
            BinaryWriter binaryWriter = new BinaryWriter(memoryStream);
            binaryWriter.Write(value);
            binaryWriter.Write(y);
            binaryWriter.Write(z);
            binaryWriter.Write(isRemove);
            binaryWriter.Write((short)num);
            binaryWriter.Write(materialIdx);
            data = memoryStream.ToArray();
        }
        capi.Network.SendBlockEntityPacket(pos, 1010, data);
        touchedBlocks.Add(pos);
    }

    /// <summary>
    /// Sends break packets for the next blocks of the break list and checks the ones already sent.
    /// Returns false when the player is out of reach (the tick stops there).
    /// </summary>
    private bool ProcessBreaking(long now, float dt)
    {
        CheckPendingBreaks(now);
        if (!isBreakingPhase)
        {
            return true;
        }
        // Blocks per second, independent of the tick length; at most 0.1 s can pile up.
        breakBudget = Math.Min(breakBudget + breakPerSecond * dt, Math.Max(1f, breakPerSecond * 0.1f));
        if (!ProcessChiselBreaks(now))
        {
            return false;
        }
        int scanned = 0;
        while (breakBudget >= 1f && breakIndex < blocksToBreak.Count && scanned < 4096)
        {
            BlockPos pos = blocksToBreak[breakIndex];
            Block block = capi.World.BlockAccessor.GetBlock(pos);
            scanned++;
            // Air, or a liquid that flowed in after the list was made: nothing to break.
            if (block == null || block.BlockId == 0 || block.IsLiquid())
            {
                breakIndex++;
                continue;
            }
            BreakCheck check = CheckBreakHere(pos, block);
            if (check == BreakCheck.TooHard && ModSettings.Instance.BreakChiselTooHard && CopyModeManager.IsChiselableFullBlock(capi, block))
            {
                // Made a chisel block first (the chisel is in hand while breaking); a chisel block the tool can break.
                if (!IsBlockInReach(pos, ServerReach.InteractSlack))
                {
                    SetReachBlocked(blocked: true);
                    return false;
                }
                SetReachBlocked(blocked: false);
                (capi.World as ClientMain)?.SendHandInteraction(2, new BlockSelection(pos, BlockFacing.NORTH, block), null, EnumHandInteract.HeldItemInteract, EnumHandInteractNw.StartHeldItemUse, firstEvent: true);
                pendingChiselBreaks.Enqueue((pos, now));
                breakIndex++;
                continue;
            }
            if (check != BreakCheck.Ok)
            {
                breakSkipped++;
                breakIndex++;
                continue;
            }
            if (!IsBlockInReach(pos, ServerReach.BreakPlaceSlack))
            {
                SetReachBlocked(blocked: true);
                return false;
            }
            SetReachBlocked(blocked: false);
            BreakBlock(pos, block);
            pendingBreaks.Enqueue((pos, now, 1));
            breakIndex++;
            breakBudget -= 1f;
        }
        if (breakIndex >= blocksToBreak.Count && pendingBreaks.Count == 0 && pendingChiselBreaks.Count == 0)
        {
            EndBreakingPhase();
        }
        return true;
    }

    /// <summary>
    /// Breaks the too hard blocks whose conversion to a chisel block has arrived. One that is still not a chisel
    /// block after the timeout (the server refused it) is left alone. False when the player is out of reach.
    /// </summary>
    private bool ProcessChiselBreaks(long now)
    {
        long timeout = capi.IsSinglePlayer ? 1500L : 3000L;
        while (pendingChiselBreaks.Count > 0)
        {
            var p = pendingChiselBreaks.Peek();
            Block block = capi.World.BlockAccessor.GetBlock(p.Pos);
            if (block == null || block.BlockId == 0)
            {
                pendingChiselBreaks.Dequeue();
                continue;
            }
            if (!(block is BlockMicroBlock))
            {
                if (now - Math.Max(p.SentMs, lastLagMs) < timeout)
                {
                    return true;
                }
                pendingChiselBreaks.Dequeue();
                breakSkipped++;
                continue;
            }
            if (CheckBreakHere(p.Pos, block) != BreakCheck.Ok)
            {
                pendingChiselBreaks.Dequeue();
                breakSkipped++;
                continue;
            }
            if (breakBudget < 1f)
            {
                return true;
            }
            if (!IsBlockInReach(p.Pos, ServerReach.BreakPlaceSlack))
            {
                SetReachBlocked(blocked: true);
                return false;
            }
            SetReachBlocked(blocked: false);
            pendingChiselBreaks.Dequeue();
            BreakBlock(p.Pos, block);
            pendingBreaks.Enqueue((p.Pos, now, 1));
            breakChiselled++;
            breakBudget -= 1f;
        }
        return true;
    }

    /// <summary>
    /// A break only counts once the block has turned into air. Blocks still standing after the timeout get
    /// another packet, up to BREAK_MAX_ATTEMPTS; if not a single block breaks, the phase is skipped.
    /// </summary>
    private void CheckPendingBreaks(long now)
    {
        long timeout = capi.IsSinglePlayer ? 1500L : 3000L;
        while (pendingBreaks.Count > 0)
        {
            var p = pendingBreaks.Peek();
            Block block = capi.World.BlockAccessor.GetBlock(p.Pos);
            bool gone = block == null || block.BlockId == 0;
            // A lag spike delays the server's answer, so the wait restarts after it.
            if (!gone && now - Math.Max(p.SentMs, lastLagMs) < timeout)
            {
                break;
            }
            bool retry = !gone && p.Attempt < BREAK_MAX_ATTEMPTS && IsBlockInReach(p.Pos, ServerReach.BreakPlaceSlack);
            if (retry && breakBudget < 1f)
            {
                break;
            }
            pendingBreaks.Dequeue();
            if (p.Attempt == 1)
            {
                breakFirstChecked++;
                if (gone)
                {
                    breakFirstOk++;
                }
            }
            if (gone)
            {
                continue;
            }
            if (retry)
            {
                BreakBlock(p.Pos, block);
                pendingBreaks.Enqueue((p.Pos, now, p.Attempt + 1));
                breakBudget -= 1f;
            }
            else
            {
                breakFailed++;
            }
        }
        if (breakFirstChecked >= 32 && breakFirstOk == 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + Lang.T("Blocks are not breaking — the server rejects it. Skipping the breaking step."));
            capi.Logger.Warning($"[AutoChisel] 0 of {breakFirstChecked} break packets worked (game mode {capi.World.Player?.WorldData?.CurrentGameMode}) — skipping the breaking phase.");
            pendingBreaks.Clear();
            pendingChiselBreaks.Clear();
            breakIndex = blocksToBreak.Count;
            breakFailed = 0;
            EndBreakingPhase();
        }
    }

    private void EndBreakingPhase()
    {
        isBreakingPhase = false;
        SetServerLag(0);
        if (breakFailed > 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.T("Could not break {0} blocks — they stay in place."), breakFailed));
        }
        if (breakChiselled > 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L("{0} too hard blocks were made chisel blocks and broken.", "Слишком твёрдых блоков сделано чизл-блоками и сломано: {0}."), breakChiselled));
        }
        if (breakSkipped > 0)
        {
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.T("Skipped {0} blocks: the tool in hand is too weak for them, or the land is claimed."), breakSkipped));
        }
        SaveProgress();
    }

    private enum BreakCheck
    {
        Ok,
        /// <summary>The held tool's tier is below the block's mining tier.</summary>
        TooHard,
        /// <summary>The land is claimed by someone else.</summary>
        Claimed
    }

    /// <summary>
    /// Same checks the bot does before breaking: the held tool's tier must reach the block's mining tier
    /// (Survival only), and the land must not be claimed by someone else.
    /// </summary>
    private BreakCheck CheckBreakHere(BlockPos pos, Block block)
    {
        IClientPlayer player = capi.World.Player;
        if (player == null)
        {
            return BreakCheck.Ok;
        }
        try
        {
            if (capi.World.Claims != null && capi.World.Claims.TestAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak) != EnumWorldAccessResponse.Granted)
            {
                return BreakCheck.Claimed;
            }
        }
        catch
        {
        }
        EnumGameMode mode = player.WorldData.CurrentGameMode;
        if (mode != EnumGameMode.Creative)
        {
            int need = block.RequiredMiningTier;
            int have = player.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible?.ToolTier ?? 0;
            if (need > have)
            {
                return BreakCheck.TooHard;
            }
        }
        return BreakCheck.Ok;
    }

    private void SetServerLag(int delayMs)
    {
        // Fire on start/stop, and while paused every time the delay moved by 100 ms (the HUD shows the number).
        if ((delayMs == 0) == (lastLagReported == 0) && Math.Abs(delayMs - lastLagReported) < 100)
        {
            return;
        }
        lastLagReported = delayMs;
        this.OnServerLagChanged?.Invoke(delayMs);
    }

    /// <summary>Breaks a block the way the client does it: a BlockPlaceOrBreak packet with mode 0.</summary>
    private void BreakBlock(BlockPos pos, Block block)
    {
        if (block == null || block.BlockId == 0)
        {
            return;
        }
        Packet_ClientBlockPlaceOrBreak packet = new Packet_ClientBlockPlaceOrBreak
        {
            X = pos.X,
            Y = pos.Y,
            Z = pos.Z,
            Mode = 0,
            BlockType = block.BlockId,
            OnBlockFace = BlockFacing.UP.Index,
            HitX = BlockBuilder.HitCenter,
            HitY = BlockBuilder.HitCenter,
            HitZ = BlockBuilder.HitCenter,
            SelectionBoxIndex = 0,
            DidOffset = 0
        };
        Packet_Client packetClient = new Packet_Client
        {
            Id = Packet_ClientIdEnum.BlockPlaceOrBreak
        };
        packetClient.SetBlockPlaceOrBreak(packet);
        capi.Network.SendPacketClient(packetClient);
    }

    private void SetToolMode(int num, BlockSelection blockSel)
    {
        ItemSlot itemSlot = capi.World.Player.InventoryManager?.ActiveHotbarSlot;
        CollectibleObject collectibleObject = itemSlot?.Itemstack?.Collectible;
        if (collectibleObject != null)
        {
            try
            {
                collectibleObject.SetToolMode(itemSlot, capi.World.Player, blockSel, num);
            }
            catch (Exception ex)
            {
                capi.Logger.VerboseDebug("[AutoChisel] ItemChisel.SetToolMode client-side threw (ignored): " + ex.Message);
            }
            Packet_Client packet_Client = new Packet_Client();
            packet_Client.Id = 27;
            Packet_ToolMode packet_ToolMode = new Packet_ToolMode();
            packet_ToolMode.Mode = num;
            packet_ToolMode.X = (blockSel?.Position?.X).GetValueOrDefault();
            packet_ToolMode.Y = (blockSel?.Position?.Y).GetValueOrDefault();
            packet_ToolMode.Z = (blockSel?.Position?.Z).GetValueOrDefault();
            packet_Client.ToolMode = packet_ToolMode;
            capi.Network.SendPacketClient(packet_Client);
            itemSlot.MarkDirty();
        }
    }

    private bool ChiselDetector()
    {
        return (capi.World.Player.InventoryManager?.ActiveHotbarSlot)?.Itemstack?.Collectible is ItemChisel;
    }

    /// <summary>The chisel works only with a hammer in the left hand; creative mode does not need one (as in vanilla).</summary>
    private bool HammerDetector()
    {
        IClientPlayer player = capi.World.Player;
        if (player?.WorldData?.CurrentGameMode == EnumGameMode.Creative)
        {
            return true;
        }
        return player?.Entity?.LeftHandItemSlot?.Itemstack?.Collectible?.Tool == EnumTool.Hammer;
    }

    /// <summary>The server's range check (<see cref="ServerReach"/>) with the slack of the packet that will be sent.</summary>
    private bool IsBlockInReach(BlockPos pos, float slack)
    {
        return ServerReach.InReach(capi, pos, slack);
    }

    private void SetReachBlocked(bool blocked)
    {
        if (reachBlocked != blocked)
        {
            reachBlocked = blocked;
            this.OnReachStateChanged?.Invoke(blocked);
        }
    }

    private void SetChiselMissing(bool missing)
    {
        if (chiselMissing != missing)
        {
            chiselMissing = missing;
            this.OnChiselMissingChanged?.Invoke(missing);
        }
    }

    private void SetHammerMissing(bool missing)
    {
        if (hammerMissing != missing)
        {
            hammerMissing = missing;
            this.OnHammerMissingChanged?.Invoke(missing);
        }
    }

    private void SetMaterialMissing(string displayName)
    {
        if (!(lastMissingMaterialName == displayName))
        {
            lastMissingMaterialName = displayName;
            this.OnMaterialMissingChanged?.Invoke(displayName);
        }
    }

    private void SetMaterialWrongSide(string message)
    {
        if (!(lastWrongSideMessage == message))
        {
            lastWrongSideMessage = message;
            this.OnMaterialWrongSideChanged?.Invoke(message);
        }
    }

    /// <summary>
    /// The same slab turned another way ("rot" variant): its texture is the same, the chisel cuts the shape, so as a
    /// material it stands in for the turn the model asks for. Players only ever carry one turn of a slab.
    /// </summary>
    private static bool IsOtherSlabTurn(Block need, Block have)
    {
        if (need?.Variant == null || have?.Variant == null || need.Id == have.Id)
        {
            return false;
        }
        if (!need.Variant.TryGetValue("rot", out string _) || !have.Variant.TryGetValue("rot", out string haveRot))
        {
            return false;
        }
        return need.CodeWithVariant("rot", haveRot).Equals(have.Code);
    }

    /// <summary>
    /// Survival: the slab or stairs the player carries instead of <paramref name="need"/> — the same block turned
    /// another way. Null when the right turn is carried, nothing of the kind is, or the settings want exact turns.
    /// </summary>
    private Block CarriedOtherTurn(Block need)
    {
        if (need?.Code == null || ModSettings.Instance.ExactMaterialTurn || capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative || FindInventorySlotWithBlock(need.Code) != null)
        {
            return null;
        }
        foreach (string name in new[] { "hotbar", "backpack" })
        {
            IInventory inv = capi.World.Player?.InventoryManager?.GetOwnInventory(name);
            if (inv == null)
            {
                continue;
            }
            foreach (ItemSlot slot in inv)
            {
                Block b = slot?.Itemstack?.Block;
                // A chisel block of one material counts as that material.
                if (b is BlockMicroBlock)
                {
                    b = (BlockColorPicker.TryGetChiselStackMaterials(slot.Itemstack, out List<int> ids) && ids.Count == 1) ? capi.World.GetBlock(ids[0]) : null;
                }
                if (b != null && b.Id != need.Id && IsSameFamily(need, b) && FindInventorySlotWithBlock(b.Code) != null)
                {
                    return b;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Blocks of the model the player carries in the very turn it asks for (null = not looked yet). Replaced as a whole
    /// on the main thread, read by the background scans.
    /// </summary>
    private volatile HashSet<int> carriedExact;

    private void RefreshCarriedExact()
    {
        MaterialMapping mapping = ActiveMapping;
        if (mapping == null || ModSettings.Instance.ExactMaterialTurn)
        {
            carriedExact = null;
            return;
        }
        HashSet<int> ids = new HashSet<int>();
        foreach (string code in new HashSet<string>(mapping.Assignments.Values))
        {
            Block b = string.IsNullOrEmpty(code) ? null : capi.World.GetBlock(new AssetLocation(code));
            if (b != null && b.Id != 0 && FindInventorySlotWithBlock(b.Code) != null)
            {
                ids.Add(b.Id);
            }
        }
        carriedExact = ids;
    }

    /// <summary>
    /// Survival with the exact turn off: the block's own material (slot 0) is the wanted one turned another way, and
    /// the player has none in the right turn. It stays as it is instead of asking for more of the same material.
    /// Slabs and stairs have rules of their own (they bring less than a block).
    /// </summary>
    private bool BaseTurnWillDo(Block need, Block own)
    {
        HashSet<int> exact = carriedExact;
        return exact != null && need != null && own != null && need.Id != own.Id && !exact.Contains(need.Id) && IsSameFamily(need, own)
            && need.Attributes?.IsTrue("chiselShapeFromCollisionBox") != true && own.Attributes?.IsTrue("chiselShapeFromCollisionBox") != true;
    }

    /// <summary>The same block, whichever way each is turned.</summary>
    private static bool IsSameFamily(Block a, Block b)
    {
        return a?.Code != null && b?.Code != null && a.FirstCodePart() == b.FirstCodePart() && BlockBuilder.FamilyKey(a) == BlockBuilder.FamilyKey(b);
    }

    /// <summary>The model itself asks for this block at the position (one of its palette indices there).</summary>
    private bool GoalUses(IEnumerable<byte> palette, Block block)
    {
        foreach (byte p in palette)
        {
            if (ActiveMapping != null && ActiveMapping.TryGet(p, out var loc) && block.Code.Equals(loc))
            {
                return true;
            }
        }
        return false;
    }

    private static readonly string[] SlabTurns = new string[6] { "down", "up", "north", "east", "south", "west" };

    /// <summary>
    /// In survival, a slab material the player doesn't carry in this turn: another turn of it already in the block
    /// (slot, turned = null), or another turn the player has (turned = that block, to be added).
    /// </summary>
    private bool SlabTurnToUse(Dictionary<int, byte> idToSlot, Block need, out Block turned, out byte slot)
    {
        turned = null;
        slot = 0;
        if (need?.Variant == null || !need.Variant.ContainsKey("rot"))
        {
            return false;
        }
        // Only when the asked turn can't be had: a turned slab may show its texture turned (rotateSides).
        if (ModSettings.Instance.ExactMaterialTurn || capi.World.Player?.WorldData?.CurrentGameMode == EnumGameMode.Creative || FindInventorySlotWithBlock(need.Code) != null)
        {
            return false;
        }
        if (idToSlot != null)
        {
            foreach (KeyValuePair<int, byte> item in idToSlot)
            {
                if (IsOtherSlabTurn(need, capi.World.GetBlock(item.Key)))
                {
                    slot = item.Value;
                    return true;
                }
            }
        }
        foreach (string side in SlabTurns)
        {
            Block v = capi.World.GetBlock(need.CodeWithVariant("rot", side));
            if (v != null && v.Id != 0 && v.Id != need.Id && FindInventorySlotWithBlock(v.Code) != null)
            {
                turned = v;
                return true;
            }
        }
        return false;
    }

    private static bool IsSameBaseDifferentOrientation(Block need, Block have)
    {
        if (need?.Code == null || have?.Code == null)
        {
            return false;
        }
        if (need.Code.Equals(have.Code))
        {
            return false;
        }
        if (!need.Code.Domain.Equals(have.Code.Domain))
        {
            return false;
        }
        if (need.FirstCodePart() != have.FirstCodePart())
        {
            return false;
        }
        if (need.Variant == null || have.Variant == null)
        {
            return false;
        }
        string[] orientationVariantGroups = OrientationVariantGroups;
        string[] array = orientationVariantGroups;
        string[] array2 = array;
        foreach (string text in array2)
        {
            if (need.Variant.ContainsKey(text) && have.Variant.ContainsKey(text) && need.Variant[text] != have.Variant[text] && need.CodeWithVariant(text, have.Variant[text]).Equals(have.Code))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>The turn of a block in words, with the game's own variant names: "west–east (we)", "down north".</summary>
    private static string NeededOrientationName(Block need)
    {
        List<string> parts = new List<string>();
        foreach (string key in new[] { "verticalorientation", "horizontalorientation", "side", "orientation", "rotation", "rot" })
        {
            if (need?.Variant != null && need.Variant.TryGetValue(key, out string v) && !string.IsNullOrEmpty(v))
            {
                parts.Add(v switch
                {
                    "we" => Lang.L("west–east (we)", "запад–восток (we)"),
                    "ns" => Lang.L("north–south (ns)", "север–юг (ns)"),
                    "ud" => Lang.L("upright (ud)", "вертикально (ud)"),
                    "north" => Lang.L("north", "север (north)"),
                    "south" => Lang.L("south", "юг (south)"),
                    "west" => Lang.L("west", "запад (west)"),
                    "east" => Lang.L("east", "восток (east)"),
                    "up" => Lang.L("up", "вверх (up)"),
                    "down" => Lang.L("down", "вниз (down)"),
                    _ => v
                });
            }
        }
        return string.Join(", ", parts);
    }

    private bool TryReportWrongSide(Block needBlock)
    {
        if (needBlock?.Code == null)
        {
            SetMaterialWrongSide(null);
            return false;
        }
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        if (inventoryManager == null)
        {
            SetMaterialWrongSide(null);
            return false;
        }

        IInventory hotbarInv = inventoryManager.GetOwnInventory("hotbar");
        IInventory backpackInv = inventoryManager.GetOwnInventory("backpack");

        // Never drops in this turn: it has to be prepared even when none is carried at all.
        Block drop = (needBlock.Drops != null && needBlock.Drops.Length > 0) ? needBlock.Drops[0]?.ResolvedItemstack?.Block : null;
        bool found = (drop != null && drop.Id != needBlock.Id && IsSameFamily(needBlock, drop)) || Scan(hotbarInv) || Scan(backpackInv);

        // Остальные инвентари игрока, кроме хотбара, рюкзака, креатива
        if (!found && inventoryManager.Inventories != null)
        {
            foreach (var kv in inventoryManager.Inventories)
            {
                IInventory inv = kv.Value;
                if (inv == null || inv == hotbarInv || inv == backpackInv)
                {
                    continue;
                }
                if (kv.Key != null && (kv.Key.Contains("creative")))
                {
                    continue;
                }
                if (Scan(inv))
                {
                    found = true;
                    break;
                }
            }
        }

        if (!found)
        {
            SetMaterialWrongSide(null);
            return false;
        }

        string arg = SafeBlockName(needBlock);
        string text = NeededOrientationName(needBlock);
        neededTurn = needBlock.Code;
        SetMaterialWrongSide(string.Format(Lang.T("Need '{0}' turned {1}: place it so, click it with the chisel, pick it up"), arg, text));
        if (!turnHintShown)
        {
            turnHintShown = true;
            capi.ShowChatMessage("[Auto Chisel 2] " + string.Format(Lang.L(
                "The model needs '{0}' turned {1}. Place the block that way, click it once with the chisel (it becomes a chisel block and keeps its turn), break it and keep it in the inventory. If the pattern doesn't matter, switch off \"Exact turn of materials\" in the settings.",
                "Модели нужен материал «{0}» с поворотом {1}. Поставьте блок этой стороной, кликните по нему зубилом один раз (он станет чизл-блоком и запомнит поворот), сломайте и держите в инвентаре. Если узор не важен, выключите в настройках «Точный поворот материалов»."), arg, text));
        }
        SetMaterialMissing(null);
        return true;

        bool Scan(IInventory inv)
        {
            if (inv == null)
            {
                return false;
            }
            foreach (ItemSlot item in inv)
            {
                ItemStack itemStack = item?.Itemstack;
                if (itemStack?.Block != null && itemStack.StackSize > 0
                    && itemStack.Block.Id != needBlock.Id && IsSameFamily(needBlock, itemStack.Block))
                {
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// A slot holding this material: the block itself or a whole chisel block of it; with the setting on, as a
    /// last resort any chisel block that brings this material along (cut, or of several materials).
    /// <paramref name="haveIds"/>: the target block's materials — a mixed block that would push it past the
    /// 255-material limit is not taken.
    /// </summary>
    private ItemSlot FindInventorySlotWithBlock(AssetLocation loc, ICollection<int> haveIds = null)
    {
        ItemSlot found = FindInventorySlotWithBlock(loc, mixed: false, haveIds);
        if (found == null && ModSettings.Instance.UseMixedChiselBlocks)
        {
            found = FindInventorySlotWithBlock(loc, mixed: true, haveIds);
        }
        return found;
    }

    /// <summary>A slab or stairs turned into a chisel block and not cut: all of its own shape, one material.</summary>
    private bool IsWholePartialChiselOf(ItemStack stack, AssetLocation loc)
    {
        if (!BlockColorPicker.TryGetChiselStackMaterials(stack, out List<int> ids) || ids.Count != 1)
        {
            return false;
        }
        Block material = capi.World.GetBlock(ids[0]);
        if (material?.Code == null || !material.Code.Equals(loc))
        {
            return false;
        }
        uint[] cuboids = BlockColorPicker.GetVoxelCuboidsFromItemStack(stack);
        if (cuboids == null)
        {
            return false;
        }
        int voxels = 0;
        CuboidWithMaterial c = new CuboidWithMaterial();
        foreach (uint u in cuboids)
        {
            BlockEntityMicroBlock.FromUint(u, c);
            voxels += c.SizeXYZ;
        }
        return voxels == MaterialVolume(material, capi.World.Player.Entity.Pos.AsBlockPos);
    }

    private bool IsMixedChiselOf(ItemStack stack, AssetLocation loc, ICollection<int> haveIds)
    {
        if (!BlockColorPicker.TryGetChiselStackMaterials(stack, out List<int> ids))
        {
            return false;
        }
        bool has = false;
        int fresh = 0;
        foreach (int id in ids)
        {
            if (capi.World.GetBlock(id)?.Code?.Equals(loc) == true)
            {
                has = true;
            }
            if (haveIds != null && !haveIds.Contains(id))
            {
                fresh++;
            }
        }
        return has && (haveIds == null || haveIds.Count + fresh <= 255);
    }

    private ItemSlot FindInventorySlotWithBlock(AssetLocation loc, bool mixed, ICollection<int> haveIds)
    {
        if (loc == null)
        {
            return null;
        }
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        if (inventoryManager == null)
        {
            return null;
        }

        IInventory hotbarInv = inventoryManager.GetOwnInventory("hotbar");
        IInventory backpackInv = inventoryManager.GetOwnInventory("backpack");

        // 1) хотбар, потом рюкзак
        ItemSlot found = Scan(hotbarInv, false) ?? Scan(backpackInv, false);
        if (found != null)
        {
            return found;
        }

        // 2) Все остальные инвентари игрока, кроме хотбара, рюкзака, креатива
        if (inventoryManager.Inventories != null)
        {
            foreach (var kv in inventoryManager.Inventories)
            {
                IInventory inv = kv.Value;
                if (inv == null || inv == hotbarInv || inv == backpackInv)
                {
                    continue;
                }
                if (kv.Key != null && (kv.Key.Contains("creative")))
                {
                    continue;
                }
                ItemSlot slot = Scan(inv, true);
                if (slot != null)
                {
                    return slot;
                }
            }
        }
        return null;

        ItemSlot Scan(IInventory inv, bool requireCanTake)
        {
            if (inv == null)
            {
                return null;
            }
            foreach (ItemSlot item in inv)
            {
                ItemStack itemStack = item?.Itemstack;
                if (itemStack?.Block == null || itemStack.Block.Code == null || itemStack.StackSize <= 0
                    || (requireCanTake && !item.CanTake()))
                {
                    continue;
                }
                if (mixed)
                {
                    if (IsMixedChiselOf(itemStack, loc, haveIds))
                    {
                        return item;
                    }
                    continue;
                }
                if (itemStack.Block.Code.Equals(loc))
                {
                    return item;
                }
                if (IsWholePartialChiselOf(itemStack, loc))
                {
                    return item;
                }
                // Уже зачизеленный предмет ("game:chiseledblock" и т.п.) у всех вариантов делит
                // один Block.Code, поэтому прямое сравнение выше его не найдёт. Если это
                // однородный, геометрически целый экземпляр материала loc — считаем эквивалентом.
                if (itemStack.Block.Code.Path.Contains("chiseled")
                    && BlockColorPicker.TryGetHomogeneousChiselMaterial(capi, itemStack.Block, itemStack, out AssetLocation matLoc)
                    && matLoc.Equals(loc))
                {
                    return item;
                }
            }
            return null;
        }
    }

    private (ItemSlot slot, InventoryBase inv, int slotId) FindEmptyInventorySlotForCreative(int chiselSlot)
    {
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        if (inventoryManager == null)
        {
            return (slot: null, inv: null, slotId: -1);
        }
        if (inventoryManager.GetOwnInventory("backpack") is InventoryBase inventoryBase)
        {
            for (int i = 0; i < inventoryBase.Count; i++)
            {
                ItemSlot itemSlot = inventoryBase[i];
                if (itemSlot != null && itemSlot.Itemstack == null)
                {
                    return (slot: itemSlot, inv: inventoryBase, slotId: i);
                }
            }
        }
        if (inventoryManager.GetOwnInventory("hotbar") is InventoryBase inventoryBase2)
        {
            for (int j = 0; j < inventoryBase2.Count; j++)
            {
                if (j != chiselSlot)
                {
                    ItemSlot itemSlot2 = inventoryBase2[j];
                    if (itemSlot2 != null && itemSlot2.Itemstack == null)
                    {
                        return (slot: itemSlot2, inv: inventoryBase2, slotId: j);
                    }
                }
            }
        }
        return (slot: null, inv: null, slotId: -1);
    }

    private int FindChiselHotbarSlot()
    {
        IInventory inventory = capi.World.Player.InventoryManager?.GetOwnInventory("hotbar");
        if (inventory == null)
        {
            return -1;
        }
        for (int i = 0; i < inventory.Count; i++)
        {
            if (inventory[i]?.Itemstack?.Collectible is ItemChisel)
            {
                return i;
            }
        }
        return -1;
    }

    private bool SwitchHotbarToBlock(AssetLocation loc)
    {
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        IInventory inventory = inventoryManager?.GetOwnInventory("hotbar");
        if (inventory == null)
        {
            return false;
        }
        for (int i = 0; i < inventory.Count; i++)
        {
            ItemStack itemStack = inventory[i]?.Itemstack;
            if (itemStack?.Block != null && itemStack.Block.Code != null && itemStack.Block.Code.Equals(loc) && itemStack.StackSize > 0)
            {
                inventoryManager.ActiveHotbarSlotNumber = i;
                return true;
            }
        }
        return false;
    }

    private void RequestMaterialInChat(AssetLocation loc)
    {
        if (loc == null)
        {
            SetMaterialMissing(null);
            return;
        }
        Block block = capi.World.GetBlock(loc);
        SetMaterialWrongSide(null);
        SetMaterialMissing((block != null) ? SafeBlockName(block) : loc.ToString());
    }

    private string SafeBlockName(Block block)
    {
        if (block?.Code == null)
        {
            return "?";
        }
        try
        {
            return new ItemStack(block).GetName() ?? block.Code.ToString();
        }
        catch
        {
            return block.Code.ToString();
        }
    }

    /// <summary>
    /// Puts the block's extra materials into it without waiting for the server. The server handles our packets
    /// in order (convert → add materials → chisel), and a chisel block appends every new material at the end of
    /// its list, so the slot each material lands in is known the moment it is sent. Only local conditions stop the
    /// conveyor here (something on the cursor, no chisel, a material missing from the inventory); server delay is
    /// handled by the shared lag pause.
    /// </summary>
    private bool EnsureMaterialsForBlock(BlockPos pos)
    {
        if (materialsInitialized.Contains(pos))
        {
            return true;
        }
        if (!blockPaletteToMatIdx.TryGetValue(pos, out var value) || value.Count == 0)
        {
            materialsInitialized.Add(pos);
            return true;
        }
        MaterialMapping activeMapping = ActiveMapping;
        if (activeMapping == null)
        {
            materialsInitialized.Add(pos);
            return true;
        }
        BlockEntityChisel blockEntityChisel = capi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityChisel;
        // Material list as the server will have it: the real one once the chisel block reached us, otherwise
        // the block that stands there (slot 0) — its conversion is already on the way.
        List<int> slots = new List<int>();
        if (blockEntityChisel?.BlockIds != null && blockEntityChisel.BlockIds.Length > 0)
        {
            slots.AddRange(blockEntityChisel.BlockIds);
        }
        else
        {
            Block standing = capi.World.BlockAccessor.GetBlock(pos);
            if (standing == null || standing.Id == 0)
            {
                materialsInitialized.Add(pos);
                return true;
            }
            if (standing is BlockMicroBlock)
            {
                // Converted, but its materials are still on the way: asking now would name one it already has.
                ServerHasChiselBlock(pos);
                return false;
            }
            slots.Add(standing.Id);
        }
        Dictionary<int, byte> dictionary = new Dictionary<int, byte>();
        for (int i = 0; i < slots.Count && i < 255; i++)
        {
            if (slots[i] != 0 && !dictionary.ContainsKey(slots[i]))
            {
                dictionary[slots[i]] = (byte)i;
            }
        }
        Dictionary<byte, byte> dictionary2 = new Dictionary<byte, byte>(value.Count);
        List<(byte, Block)> list = new List<(byte, Block)>();
        foreach (KeyValuePair<byte, byte> item3 in value)
        {
            byte key = item3.Key;
            if (!activeMapping.TryGet(key, out var loc))
            {
                continue;
            }
            Block block = capi.World.GetBlock(loc);
            if (block != null && block.Id != 0)
            {
                byte slot;
                if (dictionary.TryGetValue(block.Id, out var value3))
                {
                    dictionary2[key] = value3;
                }
                else if (TryFindRegisteredVariantSlot(dictionary, block, out slot))
                {
                    dictionary2[key] = slot;
                }
                else if (SlabTurnToUse(dictionary, block, out Block turned, out slot))
                {
                    if (turned == null)
                    {
                        dictionary2[key] = slot;
                    }
                    else
                    {
                        list.Add((key, turned));
                    }
                }
                else if (CarriedOtherTurn(block) is Block carried)
                {
                    // Logs, planks and stairs drop in one turn only: asking for another could never be met.
                    list.Add((key, carried));
                }
                else
                {
                    list.Add((key, block));
                }
            }
        }
        // Materials already in the block: AvailMaterialQuantities is how many voxels of each the block may hold in
        // all, so a material is added again only when the finished block needs more than that.
        List<(Block Block, int Times)> topUps = new List<(Block, int)>();
        byte standInFor = 0;
        Block standInBlock = null;
        int standInTimes = 0;
        ushort[] availNow = blockEntityChisel?.AvailMaterialQuantities;
        if (BlockEntityChisel.ConstrainToAvailableMaterialQuantity && availNow != null && dictionary2.Count > 0)
        {
            int[] need = VoxelsToAddPerSlot(pos, blockEntityChisel, value, out int[] missing);
            HashSet<byte> seenSlots = new HashSet<byte>();
            foreach (byte s in dictionary2.Values)
            {
                if (!seenSlots.Add(s) || s >= availNow.Length || s >= slots.Count || need == null || need[s] <= availNow[s])
                {
                    continue;
                }
                Block have = capi.World.GetBlock(slots[s]);
                if (have == null || have.Id == 0 || (standInSlots.TryGetValue(pos, out (byte Slot, byte For) done) && done.For == s))
                {
                    continue;
                }
                if (verificationAttempts > 0 && CarriedOtherTurn(have) is Block other && !GoalUses(value.Keys, other))
                {
                    standInFor = s;
                    standInBlock = other;
                    standInTimes = AddsToFill(missing[s], MaterialVolume(other, pos));
                    continue;
                }
                topUps.Add((have, AddsToFill(need[s] - availNow[s], MaterialVolume(have, pos))));
            }
        }
        // The slab or stairs that stood there (slot 0) brings only its own half: more of it for a fuller block.
        if (verificationAttempts == 0 && BlockEntityChisel.ConstrainToAvailableMaterialQuantity && baseQuotaNeeded.TryGetValue(pos, out int baseNeed))
        {
            Block standing = capi.World.GetBlock(slots[0]);
            if (standing != null && standing.Id != 0)
            {
                int perAdd = MaterialVolume(standing, pos);
                int brought = (availNow != null && availNow.Length > 0) ? availNow[0] : perAdd;
                topUps.RemoveAll(t => t.Block.Id == standing.Id);
                if (baseNeed > brought)
                {
                    topUps.Add((standing, AddsToFill(baseNeed - brought, perAdd)));
                }
            }
        }
        if (list.Count == 0 && topUps.Count == 0 && standInBlock == null)
        {
            if (dictionary2.Count > 0)
            {
                blockPaletteToMatIdx[pos] = dictionary2;
            }
            materialsInitialized.Add(pos);
            SetMaterialWrongSide(null);
            return true;
        }
        if (!ServerHasChiselBlock(pos))
        {
            return false;
        }
        // A chisel block without quota data (old saves, schematics): the server throws when a material it has is added again.
        bool noQuota = blockEntityChisel != null && availNow == null;
        if (noQuota)
        {
            topUps.Clear();
            standInBlock = null;
        }
        // ---- local checks: these really stop the conveyor until the player fixes them
        ItemSlot itemSlot = capi.World.Player.InventoryManager?.MouseItemSlot;
        if (itemSlot == null)
        {
            return false;
        }
        IWorldPlayerData worldData2 = capi.World.Player.WorldData;
        bool flag = worldData2 != null && worldData2.CurrentGameMode == EnumGameMode.Creative;
        if (itemSlot.Itemstack != null)
        {
            if (flag)
            {
                if (capi.World.Player.InventoryManager.GetOwnInventory("mouse") is InventoryBase mouseInv)
                {
                    DiscardMouseSlotViaCreativeBlackHole(mouseInv, itemSlot);
                }
                return false;
            }
            SetMouseBusy(busy: true);
            return false;
        }
        SetMouseBusy(busy: false);
        int num4 = FindChiselHotbarSlot();
        if (num4 < 0)
        {
            SetChiselMissing(missing: true);
            return false;
        }
        if (!flag)
        {
            foreach (var item4 in list)
            {
                Block item = item4.Item2;
                if (FindInventorySlotWithBlock(item.Code) == null)
                {
                    if (!ModSettings.Instance.ExactMaterialTurn || !TryReportWrongSide(item))
                    {
                        RequestMaterialInChat(item.Code);
                    }
                    return false;
                }
            }
            // A slab or stairs that needs one more of itself: ask for it instead of leaving the block short. Any turn
            // will do, the corrective pass fills the rest with it.
            foreach (var (mat, _) in topUps)
            {
                if (MaterialVolume(mat, pos) < 4096 && FindInventorySlotWithBlock(mat.Code) == null && CarriedOtherTurn(mat) == null)
                {
                    if (!ModSettings.Instance.ExactMaterialTurn || !TryReportWrongSide(mat))
                    {
                        RequestMaterialInChat(mat.Code);
                    }
                    return false;
                }
            }
            SetMaterialMissing(null);
            SetMaterialWrongSide(null);
        }
        // The server appends every material it doesn't have yet at the end of the list, in the order the item
        // brings them (BlockEntityChisel.AddMaterial): a mixed chisel block brings several at once.
        void NoteAdded(IEnumerable<int> ids)
        {
            foreach (int id in ids)
            {
                if (!slots.Contains(id))
                {
                    slots.Add(id);
                }
            }
        }
        // One "add material" packet: the server appends a new material, or raises the quota of one it has.
        bool SendMaterialOnce(Block mat, bool force)
        {
            if (flag)
            {
                if (!(capi.World.Player.InventoryManager.GetOwnInventory("mouse") is InventoryBase { Count: not 0 } inventoryBase))
                {
                    RequestMaterialInChat(mat.Code);
                    return false;
                }
                ItemSlot itemSlot2 = inventoryBase[0];
                ItemStack stack = (itemSlot2.Itemstack = new ItemStack(mat));
                itemSlot2.MarkDirty();
                SendCreativeStack(inventoryBase, 0, stack, mat.Id);
                capi.World.Player.InventoryManager.ActiveHotbarSlotNumber = num4;
                SendToolModePacket(pos, 0);
                DiscardMouseSlotViaCreativeBlackHole(inventoryBase, itemSlot2);
                SetMaterialMissing(null);
                NoteAdded(new[] { mat.Id });
                return true;
            }
            ItemSlot itemSlot3 = FindInventorySlotWithBlock(mat.Code, slots);
            if (itemSlot3 == null)
            {
                RequestMaterialInChat(mat.Code);
                return false;
            }
            // Read before sending: the stack leaves the slot with the packet.
            IEnumerable<int> brings = BlockColorPicker.TryGetChiselStackMaterials(itemSlot3.Itemstack, out List<int> stackIds)
                ? stackIds
                : new[] { mat.Id };
            if (noQuota && brings.Any(id => slots.Contains(id)))
            {
                RequestMaterialInChat(mat.Code);
                return false;
            }
            if (!SendAddMaterial(pos, itemSlot3, num4, force))
            {
                return false;
            }
            NoteAdded(brings);
            return true;
        }
        // ---- the same material turned another way, for the voxels the right turn has no quota for
        if (standInBlock != null)
        {
            for (int t = 0; t < standInTimes; t++)
            {
                if (!SendMaterialOnce(standInBlock, force: true))
                {
                    break;
                }
                int at = slots.IndexOf(standInBlock.Id);
                if (at >= 0 && at < 255)
                {
                    standInSlots[pos] = ((byte)at, standInFor);
                }
            }
        }
        // ---- raise the quota of materials the block already has
        foreach (var (mat, times) in topUps)
        {
            if (!flag && FindInventorySlotWithBlock(mat.Code) == null)
            {
                continue;
            }
            for (int t = 0; t < times; t++)
            {
                SendMaterialOnce(mat, force: true);
            }
        }
        // ---- send every missing material and note the slot it will get
        Dictionary<int, byte> added = new Dictionary<int, byte>();
        foreach (var (key2, item2) in list)
        {
            if (added.TryGetValue(item2.Id, out var already))
            {
                dictionary2[key2] = already;
                continue;
            }
            // Already brought along by a mixed chisel block sent for another material (a short quota is
            // topped up by the verification pass).
            int broughtSlot = slots.IndexOf(item2.Id);
            if (broughtSlot >= 0 && broughtSlot < 255)
            {
                added[item2.Id] = (byte)broughtSlot;
                dictionary2[key2] = (byte)broughtSlot;
                continue;
            }
            if (slots.Count >= 255)
            {
                continue;   // a chisel block holds at most 255 materials; GoalClasses already keeps the count under it
            }
            if (!SendMaterialOnce(item2, force: false))
            {
                return false;
            }
            // A partial block (snow, slab) gives less than a full block of quota: add it again until 4096.
            if (BlockEntityChisel.ConstrainToAvailableMaterialQuantity && !noQuota)
            {
                int vol = MaterialVolume(item2, pos);
                for (int t = 1; t < AddsToFill(4096, vol); t++)
                {
                    SendMaterialOnce(item2, force: true);
                }
            }
            int newSlot = slots.IndexOf(item2.Id);
            if (newSlot < 0)
            {
                newSlot = slots.Count;   // not expected: the item always brings the material asked for
                slots.Add(item2.Id);
            }
            added[item2.Id] = (byte)newSlot;
            dictionary2[key2] = (byte)newSlot;
        }
        blockPaletteToMatIdx[pos] = dictionary2;
        materialsInitialized.Add(pos);
        blockEntityChisel?.MarkDirty(redrawOnClient: true);
        return true;
    }

    private void SendCreativeStack(InventoryBase inv, int slotId, ItemStack stack, int placeholderBlockId)
    {
        try
        {
            Packet_ItemStack itemstack;
            if (stack != null && stack.StackSize > 0)
            {
                itemstack = StackConverter.ToPacket(stack);
            }
            else
            {
                Packet_ItemStack packet_ItemStack = new Packet_ItemStack();
                packet_ItemStack.ItemClass = 0;
                packet_ItemStack.ItemId = ((placeholderBlockId <= 0) ? 1 : placeholderBlockId);
                packet_ItemStack.StackSize = 0;
                packet_ItemStack.Attributes = new byte[0];
                itemstack = packet_ItemStack;
            }
            Packet_Client packetClient = new Packet_Client
            {
                Id = 10,
                CreateItemstack = new Packet_CreateItemstack
                {
                    Itemstack = itemstack,
                    TargetInventoryId = inv.InventoryID,
                    TargetSlot = slotId,
                    TargetLastChanged = inv.lastChangedSinceServerStart
                }
            };
            capi.Network.SendPacketClient(packetClient);
        }
        catch
        {
        }
    }

    private void DiscardMouseSlotViaCreativeBlackHole(InventoryBase mouseInv, ItemSlot mouseCursor)
    {
        try
        {
            if (mouseCursor?.Itemstack != null)
            {
                int stackSize = mouseCursor.Itemstack.StackSize;
                if (capi.World.Player.InventoryManager.GetOwnInventory("creative") is InventoryBase inventoryBase)
                {
                    mouseCursor.Itemstack = null;
                    mouseCursor.MarkDirty();
                    Packet_Client packetClient = new Packet_Client
                    {
                        Id = 8,
                        MoveItemstack = new Packet_MoveItemstack
                        {
                            Quantity = stackSize,
                            SourceInventoryId = mouseInv.InventoryID,
                            SourceSlot = 0,
                            SourceLastChanged = mouseInv.lastChangedSinceServerStart,
                            TargetInventoryId = inventoryBase.InventoryID,
                            TargetSlot = 99999,
                            TargetLastChanged = inventoryBase.lastChangedSinceServerStart,
                            TabIndex = 0
                        }
                    };
                    capi.Network.SendPacketClient(packetClient);
                }
            }
        }
        catch
        {
        }
    }

    private void ClearMouseSlot(int placeholderBlockId)
    {
        try
        {
            if (capi.World.Player.InventoryManager.GetOwnInventory("mouse") is InventoryBase { Count: not 0 } inventoryBase)
            {
                if (inventoryBase[0] != null)
                {
                    inventoryBase[0].Itemstack = null;
                    inventoryBase[0].MarkDirty();
                }
                SendCreativeStack(inventoryBase, 0, null, placeholderBlockId);
            }
        }
        catch
        {
        }
    }

    private static Dictionary<int, byte> BuildBlockIdToSlotMap(BlockEntityChisel be)
    {
        Dictionary<int, byte> dictionary = new Dictionary<int, byte>();
        if (be?.BlockIds == null)
        {
            return dictionary;
        }
        for (int i = 0; i < be.BlockIds.Length && i < 255; i++)
        {
            if (be.BlockIds[i] != 0)
            {
                dictionary[be.BlockIds[i]] = (byte)i;
            }
        }
        return dictionary;
    }

    private bool TryFindRegisteredVariantSlot(Dictionary<int, byte> idToSlot, Block need, out byte slot)
    {
        slot = 0;
        if (idToSlot == null || need == null || ModSettings.Instance.ExactMaterialTurn)
        {
            return false;
        }
        foreach (KeyValuePair<int, byte> item in idToSlot)
        {
            if (item.Value != 0)
            {
                Block block = capi.World.GetBlock(item.Key);
                if (block != null && IsSameBaseDifferentOrientation(need, block))
                {
                    slot = item.Value;
                    return true;
                }
            }
        }
        if (capi.World.Player?.WorldData?.CurrentGameMode != EnumGameMode.Creative)
        {
            RefreshCarriedExact();
            foreach (KeyValuePair<int, byte> item in idToSlot)
            {
                if (item.Value == 0 && BaseTurnWillDo(need, capi.World.GetBlock(item.Key)))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private byte ResolveAddMatIdx(ChiselOperation op)
    {
        MaterialMapping activeMapping = ActiveMapping;
        if (activeMapping == null || !activeMapping.TryGet(op.PaletteIdx, out var loc))
        {
            return 0;
        }
        Block block = capi.World.GetBlock(loc);
        if (block == null || block.Id == 0)
        {
            return 0;
        }
        BlockEntityChisel blockEntityChisel = capi.World.BlockAccessor.GetBlockEntity(op.Block) as BlockEntityChisel;
        if (blockEntityChisel?.BlockIds != null)
        {
            // Same rule the verification uses (exact block first, then the same block turned another way), so a
            // fix lands in the slot the check expects instead of a guessed one.
            byte slot = ExpectedSlotFor(null, op.PaletteIdx, blockEntityChisel.BlockIds, out bool registered);
            // The block's own material in another turn, while the right one was already sent and is on its way: that one.
            if (registered && slot == 0 && blockEntityChisel.BlockIds.Length != 0 && blockEntityChisel.BlockIds[0] != block.Id
                && blockPaletteToMatIdx.TryGetValue(op.Block, out var sent) && sent.TryGetValue(op.PaletteIdx, out byte sentSlot))
            {
                return sentSlot;
            }
            if (registered)
            {
                return (standInSlots.TryGetValue(op.Block, out (byte Slot, byte For) standIn) && standIn.For == slot) ? standIn.Slot : slot;
            }
        }
        if (blockPaletteToMatIdx.TryGetValue(op.Block, out var value))
        {
            if (value.TryGetValue(op.PaletteIdx, out var value2))
            {
                return value2;
            }
            foreach (KeyValuePair<byte, byte> item in value)
            {
                if (activeMapping.TryGet(item.Key, out var loc2) && loc2.Equals(loc))
                {
                    return item.Value;
                }
            }
        }
        return 0;
    }

    private bool ChiselBlockHasMaterial(BlockPos pos, AssetLocation blockLoc)
    {
        BlockEntityChisel blockEntityChisel = capi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityChisel;
        if (blockEntityChisel?.BlockIds == null)
        {
            return false;
        }
        int num = capi.World.GetBlock(blockLoc)?.Id ?? 0;
        if (num == 0)
        {
            return false;
        }
        int[] blockIds = blockEntityChisel.BlockIds;
        int[] array = blockIds;
        int[] array2 = array;
        foreach (int num2 in array2)
        {
            if (num2 == num)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Quota one item of this block adds, computed like the game does (its collision boxes in voxels).</summary>
    private int MaterialVolume(Block block, BlockPos pos)
    {
        Cuboidf[] boxes = null;
        try
        {
            boxes = block.GetCollisionBoxes(capi.World.BlockAccessor, pos);
        }
        catch
        {
        }
        if (boxes == null)
        {
            boxes = new Cuboidf[1] { Cuboidf.Default() };
        }
        int num = 0;
        foreach (Cuboidf c in boxes)
        {
            num += new Cuboidi((int)(16f * c.X1), (int)(16f * c.Y1), (int)(16f * c.Z1), (int)(16f * c.X2), (int)(16f * c.Y2), (int)(16f * c.Z2)).SizeXYZ;
        }
        // A block with no volume (a flat or empty shape) still gets one add; the verification reports the rest.
        return Math.Max(1, num);
    }

    /// <summary>
    /// For each material slot of the block: how many voxels of it there will be once the model's are added to those
    /// already there; 0 when nothing has to be added (<paramref name="missing"/>: only those to add). Null when the block or its goal can't be read; then nothing is topped up.
    /// </summary>
    private int[] VoxelsToAddPerSlot(BlockPos pos, BlockEntityChisel be, Dictionary<byte, byte> paletteMap, out int[] missing)
    {
        missing = null;
        if (be?.VoxelCuboids == null || be.BlockIds == null || myVox == null)
        {
            return null;
        }
        if (!myVox.GetVoxelBlocksReadOnly().TryGetValue(pos, out VoxelBlockData goal) || goal == null)
        {
            return null;
        }
        int[] ids = be.BlockIds;
        DecodeCuboids(be.VoxelCuboids.ToArray(), out bool[,,] have, out byte[,,] mats);
        HashSet<byte> allowed = (paletteMap != null && paletteMap.Count > 0) ? new HashSet<byte>(paletteMap.Keys) : null;
        GoalSlotCache cache = new GoalSlotCache(this, ActiveMapping, allowed, myVox.Palette, paletteMap, ids);
        int[] need = new int[Math.Max(ids.Length, 1)];
        int[] there = new int[need.Length];
        for (int x = 0; x < 16; x++)
        {
            for (int y = 0; y < 16; y++)
            {
                for (int z = 0; z < 16; z++)
                {
                    if (have[x, y, z] && mats[x, y, z] < there.Length)
                    {
                        there[mats[x, y, z]]++;
                    }
                    if (!goal.Voxels[x, y, z])
                    {
                        continue;
                    }
                    byte b = goal.MaterialIndex[x, y, z];
                    cache.Resolve(b);
                    if (!cache.Registered[b])
                    {
                        continue;
                    }
                    byte s = cache.Slot[b];
                    if (s < need.Length && !(have[x, y, z] && mats[x, y, z] == s))
                    {
                        need[s]++;
                    }
                }
            }
        }
        missing = (int[])need.Clone();
        for (int s = 0; s < need.Length; s++)
        {
            need[s] = (need[s] > 0) ? need[s] + there[s] : 0;
        }
        return need;
    }

    /// <summary>How many "add material" packets cover <paramref name="missing"/> voxels of quota (at most 8).</summary>
    private static int AddsToFill(int missing, int perAdd)
    {
        if (missing <= 0)
        {
            return 0;
        }
        return Math.Min(8, (missing + perAdd - 1) / Math.Max(1, perAdd));
    }

    private bool SendAddMaterial(BlockPos pos, ItemSlot materialSlot, int chiselSlot, bool force = false)
    {
        // The chisel block may not have reached us yet: its conversion was sent first, and the server handles
        // our packets in order, so the material still lands in it.
        BlockEntityChisel blockEntityChisel = capi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityChisel;
        Block block = materialSlot.Itemstack?.Block;
        if (block == null || block.Id == 0)
        {
            return false;
        }
        int stackSize = materialSlot.Itemstack.StackSize;
        if (stackSize <= 0)
        {
            return false;
        }
        // force: the material is there but its quota is short — adding it again raises the quota.
        if (!force && blockEntityChisel?.BlockIds != null)
        {
            int[] blockIds = blockEntityChisel.BlockIds;
            int[] array = blockIds;
            int[] array2 = array;
            foreach (int num in array2)
            {
                if (num == block.Id)
                {
                    return true;
                }
            }
        }
        IPlayerInventoryManager inventoryManager = capi.World.Player.InventoryManager;
        ItemSlot mouseItemSlot = inventoryManager.MouseItemSlot;
        InventoryBase inventory = materialSlot.Inventory;
        int slotId = inventory.GetSlotId(materialSlot);
        if (slotId < 0)
        {
            return false;
        }
        ItemStackMoveOperation op = new ItemStackMoveOperation(capi.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, stackSize);
        object obj = inventory.ActivateSlot(slotId, mouseItemSlot, ref op);
        if (mouseItemSlot.Itemstack == null)
        {
            return false;
        }
        if (obj is Packet_Client packetClient)
        {
            capi.Network.SendPacketClient(packetClient);
        }
        inventoryManager.ActiveHotbarSlotNumber = chiselSlot;
        SendToolModePacket(pos, 0);
        if (mouseItemSlot.Itemstack != null)
        {
            ItemStackMoveOperation op2 = new ItemStackMoveOperation(capi.World, EnumMouseButton.Left, (EnumModifierKey)0, EnumMergePriority.AutoMerge, mouseItemSlot.Itemstack.StackSize);
            object obj2 = inventory.ActivateSlot(slotId, mouseItemSlot, ref op2);
            if (obj2 is Packet_Client packetClient2)
            {
                capi.Network.SendPacketClient(packetClient2);
            }
        }
        return true;
    }

    private void Diag(string msg)
    {
        capi.Logger.VerboseDebug("[AutoChisel] " + msg);
    }

    /// <summary>
    /// With a block on the cursor the server adds it to the chisel block, whatever the mode. Mode 0, not -1: should the
    /// cursor be empty there, the mode is stored in the chisel, and -1 would make the next stroke throw.
    /// </summary>
    private void SendToolModePacket(BlockPos pos, int mode)
    {
        Packet_Client packet_Client = new Packet_Client();
        packet_Client.Id = 27;
        Packet_ToolMode packet_ToolMode = new Packet_ToolMode();
        packet_ToolMode.Mode = mode;
        packet_ToolMode.X = pos.X;
        packet_ToolMode.Y = pos.Y;
        packet_ToolMode.Z = pos.Z;
        packet_Client.ToolMode = packet_ToolMode;
        capi.Network.SendPacketClient(packet_Client);
    }

    private string GetProgressFilePath()
    {
        return ProgressPathFor(myVox.GetFileName());
    }

    /// <summary>Progress file of a model. A model in a subfolder of models ("Фонтаны\fountain") gets a flat
    /// file name, so every progress file stays in the progress folder where FindProgressFile looks.</summary>
    internal static string ProgressPathFor(string modelName)
    {
        string flat = (modelName ?? "").Replace('\\', '~').Replace('/', '~');
        return Path.Combine(ModPaths.Progress, flat + "_progress.json");
    }

    private void SaveProgress()
    {
        if (BreakOnly)
        {
            return;   // the break phase before building is saved with the build (AutomaticChiselling.SaveRun)
        }
        ChiselProgress value = ChiselProgress.Of(myVox, PreserveSurroundings, AdditiveOverlay);
        value.Stage = ChiselProgress.StageChisel;
        value.Percent = verifying ? 100f : ProgressPercent;
        value.Built = Built;
        value.ReadyPlaced = ChiselProgress.PackPositions(ReadyPlaced);
        value.CurrentIndex = CompletedOperations;
        value.TotalOperations = TotalOperations;
        if (value.MaterialAssignments == null && ActiveMapping != null && !ActiveMapping.IsEmpty)
        {
            // No materials of its own: the block that was in hand at Start (carving into blocks).
            value.MaterialAssignments = new Dictionary<byte, string>(ActiveMapping.Assignments);
        }
        value.OverlayCarvedBlocks = AdditiveOverlay ? (ChiselProgress.PackPositions(overlayCarvedBlocks) ?? new List<string>()) : null;
        value.Save(capi);
    }

    private void DeleteProgressFile()
    {
        try
        {
            string progressFilePath = GetProgressFilePath();
            if (File.Exists(progressFilePath))
            {
                File.Delete(progressFilePath);
            }
        }
        catch (Exception)
        {
        }
    }

    public static void DeleteProgressFile(string modelFileName)
    {
        if (string.IsNullOrEmpty(modelFileName))
        {
            return;
        }
        try
        {
            string path = ProgressPathFor(modelFileName);
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
        }
    }

    public static void RenameProgressFile(string oldName, string newName)
    {
        if (string.IsNullOrEmpty(oldName) || string.IsNullOrEmpty(newName))
        {
            return;
        }
        try
        {
            string text = ProgressPathFor(oldName);
            if (!File.Exists(text))
            {
                return;
            }
            string text2 = ProgressPathFor(newName);
            ChiselProgress chiselProgress = JsonConvert.DeserializeObject<ChiselProgress>(File.ReadAllText(text));
            if (chiselProgress != null)
            {
                chiselProgress.ModelFileName = newName;
                string contents = JsonConvert.SerializeObject(chiselProgress, Formatting.Indented);
                if (string.Equals(text, text2, StringComparison.OrdinalIgnoreCase) && !string.Equals(text, text2, StringComparison.Ordinal))
                {
                    string text3 = text2 + ".tmp";
                    File.WriteAllText(text3, contents);
                    File.Delete(text);
                    File.Move(text3, text2);
                }
                else
                {
                    File.WriteAllText(text2, contents);
                    File.Delete(text);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    public static void DeleteAllProgressFiles()
    {
        try
        {
            if (!Directory.Exists(ModPaths.Progress))
            {
                return;
            }
            string[] files = Directory.GetFiles(ModPaths.Progress, "*_progress.json");
            string[] array = files;
            string[] array2 = array;
            foreach (string path in array2)
            {
                try
                {
                    File.Delete(path);
                }
                catch
                {
                }
            }
        }
        catch (Exception)
        {
        }
    }

    /// <summary>Saved in this world, or before the world was kept in the file.</summary>
    private static bool OfWorld(ChiselProgress p, string world)
    {
        return string.IsNullOrEmpty(p.World) || p.World == world;
    }

    /// <summary>Saved progress of a model in the world <paramref name="world"/>, or null.</summary>
    public static ChiselProgress LoadProgress(string filename, string world)
    {
        try
        {
            string path = ProgressPathFor(filename);
            if (!File.Exists(path))
            {
                return null;
            }
            string value = File.ReadAllText(path);
            ChiselProgress progress = JsonConvert.DeserializeObject<ChiselProgress>(value);
            return (progress != null && OfWorld(progress, world)) ? progress : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The run saved last in the world <paramref name="world"/>, or null.</summary>
    public static ChiselProgress FindProgressFile(string world)
    {
        string progress = ModPaths.Progress;
        if (!Directory.Exists(progress))
        {
            return null;
        }
        foreach (string path in Directory.GetFiles(progress, "*_progress.json").OrderByDescending(File.GetLastWriteTimeUtc))
        {
            try
            {
                ChiselProgress chiselProgress = JsonConvert.DeserializeObject<ChiselProgress>(File.ReadAllText(path));
                if (chiselProgress != null && !string.IsNullOrEmpty(chiselProgress.ModelFileName) && OfWorld(chiselProgress, world))
                {
                    return chiselProgress;
                }
            }
            catch (Exception)
            {
                // A broken file does not hide the others.
            }
        }
        return null;
    }
}
