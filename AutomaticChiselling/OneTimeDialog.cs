using System;
using System.Linq;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>
/// A window made anew each time it is opened. The game keeps every dialog that was ever opened, with its textures,
/// until the world is left, so one that will not be opened again takes itself off that list when it closes.
/// </summary>
public abstract class OneTimeDialog : GuiDialog
{
	protected OneTimeDialog(ICoreClientAPI capi)
		: base(capi)
	{
	}

	public override void OnGuiClosed()
	{
		base.OnGuiClosed();
		// Not at once: the click that closes the window is still being handled by its buttons.
		capi.Event.EnqueueMainThreadTask(delegate
		{
			if (!IsOpened())
			{
				capi.Gui.LoadedGuis.Remove(this);
				Dispose();
				ClearComposers();
			}
		}, "autochisel_closewindow");
	}

	/// <summary>
	/// Closes an open window of the same kind: they share one name in the game's list of window contents, and
	/// making the next one clears the previous one. (A name of its own for each kept all of them.)
	/// </summary>
	protected static void CloseOpen<T>(ICoreClientAPI capi) where T : GuiDialog
	{
		foreach (T d in capi.Gui.OpenedGuis.OfType<T>().ToArray())
		{
			d.TryClose();
		}
	}
}
