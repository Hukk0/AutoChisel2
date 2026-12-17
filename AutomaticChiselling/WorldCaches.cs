namespace AutomaticChiselling;

/// <summary>
/// The static caches that hold things of one world: blocks, item stacks, the api, or answers keyed by block id.
/// Static fields outlive the world, and a single reference to a block or to the api keeps that whole world
/// (chunks, entities, the game client) from being collected after the player leaves it; block ids also differ
/// between worlds. Cleared when a world starts and when it is left.
/// </summary>
internal static class WorldCaches
{
	public static void Clear()
	{
		// Colours, palette textures and the resolved palette block lists.
		MaterialColors.ClearCache();
		FloatingSupport.ClearCache();
		MaterialRulePopup.ClearIndex();
		CollectiblePickerPopup.ClearIndex();
		PixelArtGenerator.ClearPrepared();
		VanillaWidgets.Forget();
		MemoryRelease.Forget();
		BackgroundWork.Forget();
	}
}
