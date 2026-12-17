using System;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace AutomaticChiselling;

/// <summary>
/// The server's range check, repeated on the client so nothing is sent that the server would throw away.
/// Same as ServerPlayer.isInInteractionRangeOf (1.22 and 1.23): from the player's eyes (feet position plus
/// LocalEyePos) to the nearest point of the block's selection boxes, at most range + slack. A block without
/// selection boxes (air) is measured to its corner (X, Y, Z), as the server does. The server's range is the
/// player's picking range (4.5 in survival); here it is the reach setting, kept at 4.5 or less until the server
/// limit is lifted.
/// </summary>
public static class ServerReach
{
    /// <summary>Block entity packets (chisel voxels, chisel rotation): CachedAccessPerms checks with the default slack.</summary>
    public const float ChiselSlack = 0.25f;

    /// <summary>BlockPlaceOrBreak packets (breaking and placing): 0.7 on 1.22 servers, 0.25 on 1.23; the smaller one passes both.</summary>
    public const float BreakPlaceSlack = 0.25f;

    /// <summary>Hand interaction (the chisel turning a whole block into a chisel block): 0 on 1.22 servers, 0.25 on 1.23.</summary>
    public const float InteractSlack = 0f;

    // Chisel blocks: on the client the chisel in hand turns the selection boxes into voxel boxes of the chisel's
    // size; the server measures to the block's own boxes, so those are read here.
    private static readonly FieldInfo StdBoxes = typeof(BlockEntityMicroBlock).GetField("selectionBoxesStd", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo MetaBoxes = typeof(BlockEntityMicroBlock).GetField("selectionBoxesMetaMode", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>Slack of a chisel operation on this block: a chisel block takes block entity packets, any other block is turned into one first.</summary>
    public static float ChiselOpSlack(ICoreClientAPI capi, BlockPos pos)
    {
        return capi.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityChisel ? ChiselSlack : InteractSlack;
    }

    public static bool InReach(ICoreClientAPI capi, BlockPos pos, float slack)
    {
        if (pos == null)
        {
            return false;
        }
        IClientPlayer player = capi?.World?.Player;
        if (player?.Entity == null)
        {
            return true;
        }
        EnumGameMode mode = player.WorldData.CurrentGameMode;
        if (mode == EnumGameMode.Creative || mode == EnumGameMode.Spectator)
        {
            return true;
        }
        if (player.Entity.Pos.Dimension != pos.dimension)
        {
            return false;
        }
        Vec3d eye = player.Entity.Pos.XYZ.Add(player.Entity.LocalEyePos);
        float range = ModSettings.Instance.Reach + slack;
        Cuboidf[] boxes = SelectionBoxes(capi.World.BlockAccessor, pos);
        if (boxes == null || boxes.Length == 0)
        {
            double dx = pos.X - eye.X;
            double dy = pos.Y - eye.Y;
            double dz = pos.Z - eye.Z;
            return dx * dx + dy * dy + dz * dz < (double)(range * range);
        }
        double nearest = double.PositiveInfinity;
        foreach (Cuboidf box in boxes)
        {
            nearest = Math.Min(nearest, box.ToDouble().Translate(pos.X, pos.Y, pos.Z).ShortestDistanceFrom(eye.X, eye.Y, eye.Z));
        }
        return nearest <= (double)range;
    }

    /// <summary>The boxes the server sees for this block.</summary>
    private static Cuboidf[] SelectionBoxes(IBlockAccessor ba, BlockPos pos)
    {
        Block block = ba.GetBlock(pos);
        if (block is BlockMicroBlock && ba.GetBlockEntity(pos) is BlockEntityMicroBlock be && StdBoxes != null)
        {
            Cuboidf[] std = StdBoxes.GetValue(be) as Cuboidf[];
            object meta = MetaBoxes?.GetValue(be);
            if ((std == null || std.Length == 0) && meta == null)
            {
                return new Cuboidf[1] { Cuboidf.Default() };
            }
            return std;
        }
        try
        {
            return block?.GetSelectionBoxes(ba, pos);
        }
        catch
        {
            return null;
        }
    }
}
