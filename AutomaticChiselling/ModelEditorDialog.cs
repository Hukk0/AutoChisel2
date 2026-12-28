using System;
using System.Collections.Generic;
using System.Threading;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>
/// The model editor over the whole screen, after MagicaVoxel's: the same brushes, keys and camera, but the model is one
/// piece of any size instead of a scene of 256³ boxes. Opened by the button in the upper right corner of a preview.
/// This file: the window, the mouse and the keys. ModelEditorDialog.Tools.cs: what the tools do;
/// ModelEditorDialog.Panels.cs: the panels.
/// </summary>
public sealed partial class ModelEditorDialog : OneTimeDialog
{
	/// <summary>Largest model that can be opened, in 16³ cells (a solid cube of 3200 voxels).</summary>
	internal const long MostCells = 8_000_000;

	/// <summary>What is edited and what becomes of it.</summary>
	internal sealed class Job
	{
		public VoxelsStorage Storage;

		/// <summary>The model's name in the library; null when it was never saved.</summary>
		public string Name;

		/// <summary>The name offered for a new file.</summary>
		public string NewName;

		public MaterialMapping Mapping;

		public double Yaw = GpuModelView.DefaultYaw, Pitch = GpuModelView.DefaultPitch;

		/// <summary>Writes the model (worker thread): cells, palette, name, and whether that is a new model. Returns the name it got.</summary>
		public System.Func<SourceVoxels, byte[][], string, bool, string> Write;

		/// <summary>The model was written (main thread): its name, new or not.</summary>
		public Action<string, bool> Saved;

		public Action Closed;
	}

	private readonly Job job;

	private readonly EditVoxels voxels;

	private readonly EditView view;

	private readonly bool aligned;

	private string name;

	/// <summary><see cref="EditVoxels.State"/> as it was saved last.</summary>
	private object savedState;

	private bool Unsaved => voxels.State != savedState;

	/// <summary>A long operation is running on a worker: the model must not be touched.</summary>
	private bool busy;

	private string busyText;

	private bool closed;

	private GuiDialog popup;

	private bool PopupOpen => popup != null && popup.IsOpened();

	public override string ToggleKeyCombinationCode => null;

	public override bool PrefersUngrabbedMouse => true;

	public override bool CaptureAllInputs() => true;

	/// <summary>Buttons as they are pressed, not as the player's hotkeys for the world want them: with Ctrl or Alt held too.</summary>
	public override bool CaptureRawMouse() => true;

	internal EditVoxels Voxels => voxels;

	internal EditView View => view;

	internal bool Busy => busy;

	internal ModelEditorDialog(ICoreClientAPI capi, Job job)
		: base(capi)
	{
		this.job = job;
		name = job.Name;
		aligned = job.Storage.IsBlockAligned;
		byte[][] palette = new byte[256][];
		for (int i = 0; i < 256; i++)
		{
			byte[] c = job.Storage.Palette != null && i < job.Storage.Palette.Length ? job.Storage.Palette[i] : null;
			palette[i] = c == null || c.Length < 3 ? new byte[4] : new byte[4] { c[0], c[1], c[2], c.Length > 3 ? c[3] : (byte)255 };
		}
		foreach (byte i in job.Storage.UsedPaletteIndices)
		{
			used[i] = true;
			palette[i][3] = 255;
		}
		for (int i = 0; i < 256; i++)
		{
			// Places without a colour come as empty ones or as this grey.
			if (!used[i] && palette[i][0] == 180 && palette[i][1] == 180 && palette[i][2] == 180)
			{
				palette[i] = new byte[4];
			}
		}
		voxels = new EditVoxels(job.Storage.Source, palette);
		view = new EditView(capi, voxels) { Yaw = job.Yaw, Pitch = job.Pitch };
		brush = new EditBrush { Voxels = voxels };
		colour = job.Storage.UsedPaletteIndices.Count > 0 ? job.Storage.UsedPaletteIndices[0] : (byte)1;
		SortPalette();
		floor = voxels.Bounds.IsEmpty ? 0 : voxels.Bounds.MinY;
		BoundsChanged();
		savedState = voxels.State;
	}

	// ------------------------------------------------------------------ places on the screen

	/// <summary>Screen pixels per unit of the editor's layout: the game's scale, smaller where the panels would not fit.</summary>
	private double S => Math.Min(RuntimeEnv.GUIScale, Math.Min(capi.Render.FrameHeight / 720.0, capi.Render.FrameWidth / 1100.0));

	private double PixelW => capi.Render.FrameWidth;

	private double PixelH => capi.Render.FrameHeight;

	private const double TopH = 34.0, HintH = 24.0, LeftW = 218.0, EditW = 212.0;

	// The picture of the model, in screen pixels.
	private int viewX, viewY, viewW, viewH;

	private void Place()
	{
		double s = S;
		viewX = (int)Math.Round(LeftW * s);
		viewY = (int)Math.Round(TopH * s);
		viewW = Math.Max(16, (int)Math.Round(PixelW - EditW * s) - viewX);
		viewH = Math.Max(16, (int)Math.Round(PixelH - HintH * s) - viewY);
		view.SetSize(viewW, viewH);
	}

	private bool InView(double x, double y)
	{
		return x >= viewX && y >= viewY && x < viewX + viewW && y < viewY + viewH;
	}

	// ------------------------------------------------------------------ frame

	private bool framed;

	private string failed;

	public override void OnRenderGUI(float deltaTime)
	{
		if (closed)
		{
			return;
		}
		Place();
		if (!framed)
		{
			framed = true;
			view.Frame(voxels.Bounds);
		}
		Fly(deltaTime);
		if (!busy)
		{
			Hover();
		}
		int tex = 0;
		if (failed == null)
		{
			try
			{
				view.Hold = busy;
				tex = view.Render();
			}
			catch (Exception e)
			{
				failed = e.Message;
				capi.Logger.Error("[AutoChisel] Editor: the graphics card refused: " + e);
			}
		}
		if (tex != 0)
		{
			capi.Render.Render2DTexturePremultipliedAlpha(tex, viewX, viewY, viewW, viewH);
		}
		RenderPanels();
	}

	/// <summary>W A S D Q E move the camera, faster the farther it is; Shift three times as fast.</summary>
	private void Fly(float dt)
	{
		if (PopupOpen || Held(GlKeys.ControlLeft) || Held(GlKeys.ControlRight))
		{
			return;
		}
		double x = (Held(GlKeys.D) ? 1 : 0) - (Held(GlKeys.A) ? 1 : 0), y = (Held(GlKeys.Q) ? 1 : 0) - (Held(GlKeys.E) ? 1 : 0), z = (Held(GlKeys.W) ? 1 : 0) - (Held(GlKeys.S) ? 1 : 0);
		if (x == 0.0 && y == 0.0 && z == 0.0)
		{
			return;
		}
		double step = Math.Min(dt, 0.1) * Math.Max(20.0, view.Distance * 0.9) * (Shift ? 3.0 : 1.0);
		view.Shift(x * step, y * step, z * step);
	}

	private bool Held(GlKeys key)
	{
		bool[] keys = capi.Input.KeyboardKeyStateRaw;
		return keys != null && (int)key < keys.Length && keys[(int)key];
	}

	private bool Shift => Held(GlKeys.ShiftLeft) || Held(GlKeys.ShiftRight);

	private bool Ctrl => Held(GlKeys.ControlLeft) || Held(GlKeys.ControlRight);

	private bool Alt => Held(GlKeys.AltLeft) || Held(GlKeys.AltRight);

	// ------------------------------------------------------------------ mouse

	private enum Drag { None, Turn, Pan, Tool, Panel }

	private Drag drag;

	private double dragX, dragY, dragYaw, dragPitch;

	public override void OnMouseDown(MouseEvent args)
	{
		args.Handled = true;
		if (PopupOpen)
		{
			// A click beside the popup closes it, as Cancel does.
			popup.TryClose();
			return;
		}
		uiDirty = true;
		if (drag != Drag.None)
		{
			return;
		}
		(dragX, dragY) = (args.X, args.Y);
		if (!InView(args.X, args.Y))
		{
			if (args.Button == EnumMouseButton.Left && PanelMouseDown(args.X, args.Y))
			{
				drag = Drag.Panel;
			}
			return;
		}
		if (args.Button == EnumMouseButton.Left && OptionsMouseDown(args.X, args.Y))
		{
			drag = Drag.Panel;
			return;
		}
		if (args.Button == EnumMouseButton.Right)
		{
			drag = Drag.Turn;
			(dragYaw, dragPitch) = (view.Yaw, view.Pitch);
		}
		else if (args.Button == EnumMouseButton.Middle || (args.Button == EnumMouseButton.Left && Held(GlKeys.Space)))
		{
			drag = Drag.Pan;
		}
		else if (args.Button == EnumMouseButton.Left && !busy)
		{
			drag = Drag.Tool;
			ToolDown(args.X - viewX, args.Y - viewY);
		}
	}

	public override void OnMouseMove(MouseEvent args)
	{
		if (PopupOpen)
		{
			return;
		}
		args.Handled = true;
		switch (drag)
		{
		case Drag.Turn:
			view.Rotate(dragYaw - (args.X - dragX) * (Math.PI / 400.0), dragPitch - (args.Y - dragY) * (Math.PI / 400.0));
			break;
		case Drag.Pan:
			view.Pan(args.X - dragX, args.Y - dragY);
			(dragX, dragY) = (args.X, args.Y);
			break;
		case Drag.Tool:
			if (!busy)
			{
				ToolMove(args.X - viewX, args.Y - viewY);
			}
			break;
		case Drag.Panel:
			PanelMouseMove(args.X, args.Y);
			break;
		}
	}

	public override void OnMouseUp(MouseEvent args)
	{
		if (PopupOpen)
		{
			return;
		}
		args.Handled = true;
		Drag was = drag;
		drag = Drag.None;
		uiDirty = true;
		if (was == Drag.Tool && !busy)
		{
			ToolUp(args.X - viewX, args.Y - viewY);
		}
		else if (was == Drag.Panel)
		{
			PanelMouseUp();
		}
	}

	public override void OnMouseWheel(MouseWheelEventArgs args)
	{
		args.SetHandled();
		if (PopupOpen)
		{
			return;
		}
		double mx = capi.Input.MouseX, my = capi.Input.MouseY;
		float delta = args.deltaPrecise != 0f ? args.deltaPrecise : args.delta;
		if (!InView(mx, my) || delta == 0f)
		{
			return;
		}
		if (drag == Drag.Tool)
		{
			// While a shape is being drawn the wheel makes it higher.
			ToolWheel(Math.Sign(delta) * (Shift ? 8 : 1), mx - viewX, my - viewY);
			return;
		}
		if (Ctrl && Alt)
		{
			Resize(Math.Sign(delta));
			return;
		}
		if (!busy)
		{
			view.Zoom(Math.Pow(1.0 / 1.18, delta), mx - viewX, my - viewY);
		}
	}

	// ------------------------------------------------------------------ keys

	public override void OnKeyPress(KeyEvent args)
	{
		if (!PopupOpen)
		{
			args.Handled = true;
		}
	}

	public override bool OnEscapePressed()
	{
		// The game would close every open window at once.
		return false;
	}

	public override void OnKeyDown(KeyEvent args)
	{
		GlKeys key = (GlKeys)args.KeyCode;
		if (PopupOpen)
		{
			if (key == GlKeys.Escape)
			{
				popup.TryClose();
				args.Handled = true;
			}
			return;
		}
		args.Handled = true;
		uiDirty = true;
		if (key == GlKeys.Escape)
		{
			Escape();
			return;
		}
		if (busy || drag == Drag.Tool)
		{
			return;
		}
		if (args.CtrlPressed)
		{
			switch (key)
			{
			case GlKeys.Z:
				if (args.ShiftPressed)
				{
					Redo();
				}
				else
				{
					Undo();
				}
				break;
			case GlKeys.Y:
				Redo();
				break;
			case GlKeys.S:
				if (args.ShiftPressed)
				{
					SaveAsNew();
				}
				else
				{
					Save();
				}
				break;
			case GlKeys.A:
				SelectAll();
				break;
			case GlKeys.D:
				SelectNone();
				break;
			case GlKeys.I:
				SelectInverse();
				break;
			case GlKeys.C:
				Copy();
				break;
			case GlKeys.X:
				Cut();
				break;
			case GlKeys.V:
				Paste();
				break;
			case GlKeys.E:
				Toggle(ref view.Edges);
				break;
			case GlKeys.G:
				Toggle(ref view.Blocks);
				break;
			case GlKeys.Number1:
			case GlKeys.Number2:
			case GlKeys.Number3:
				ToggleThrough(key - GlKeys.Number1);
				break;
			}
			return;
		}
		switch (key)
		{
		case GlKeys.V:
			SetShape(Shape.Voxel);
			break;
		case GlKeys.F:
			SetShape(Shape.Face);
			break;
		case GlKeys.B:
			SetShape(Shape.Box);
			break;
		case GlKeys.L:
			SetShape(Shape.Line);
			break;
		case GlKeys.P:
			SetShape(Shape.Stamp);
			break;
		case GlKeys.T:
			SetTool(Tool.Attach);
			break;
		case GlKeys.R:
			SetTool(Tool.Erase);
			break;
		case GlKeys.G:
			SetTool(Tool.Paint);
			break;
		case GlKeys.M:
			SetTool(Tool.Marquee);
			break;
		case GlKeys.N:
			SetTool(Tool.Wand);
			break;
		case GlKeys.C:
			SetTool(Tool.Move);
			break;
		case GlKeys.I:
			FillColour();
			break;
		case GlKeys.Delete:
		case GlKeys.BackSpace:
			DeleteSelected();
			break;
		case GlKeys.Number1:
		case GlKeys.Number2:
		case GlKeys.Number3:
			ToggleMirror(key - GlKeys.Number1);
			break;
		case GlKeys.Number5:
		case GlKeys.Home:
			view.Frame(voxels.Bounds);
			break;
		case GlKeys.Minus:
		case GlKeys.KeypadMinus:
			Resize(-1);
			break;
		case GlKeys.Plus:
		case GlKeys.KeypadAdd:
			Resize(1);
			break;
		case GlKeys.Left:
		case GlKeys.Right:
		case GlKeys.Up:
		case GlKeys.Down:
		case GlKeys.PageUp:
		case GlKeys.PageDown:
			Nudge(key, args.ShiftPressed ? 16 : 1);
			break;
		}
	}

	private void Escape()
	{
		if (busy)
		{
			return;
		}
		if (drag == Drag.Tool)
		{
			drag = Drag.None;
			ToolCancel();
			return;
		}
		if (voxels.Selection != null)
		{
			SelectNone();
			return;
		}
		AskClose();
	}

	private void Toggle(ref bool what)
	{
		what = !what;
		view.Touch();
	}

	// ------------------------------------------------------------------ work in the background

	/// <summary>Operations on models up to this size are done at once, larger ones on a worker.</summary>
	internal static long AtOnce = 300_000;

	/// <summary>Changes the model as one step that can be undone.</summary>
	private void Change(string what, Action change, Action after = null, bool quick = false)
	{
		if (busy)
		{
			return;
		}
		DropGhost();
		if (quick || voxels.Count <= AtOnce)
		{
			voxels.Begin();
			try
			{
				change();
				voxels.End();
			}
			catch (Exception e)
			{
				if (voxels.InStep)
				{
					voxels.Cancel();
				}
				Tell(e.Message);
			}
			BoundsChanged();
			after?.Invoke();
			return;
		}
		busy = true;
		busyText = what;
		uiDirty = true;
		voxels.Begin();
		BackgroundWork.RunModel(capi, delegate
		{
			change();
			voxels.End();
			return true;
		}, delegate
		{
			EndBusy();
			after?.Invoke();
		}, delegate (Exception e)
		{
			if (voxels.InStep)
			{
				voxels.Cancel();
			}
			EndBusy();
			Tell(e.Message);
		});
	}

	private void EndBusy()
	{
		busy = false;
		uiDirty = true;
		if (closed)
		{
			Release();
			return;
		}
		BoundsChanged();
	}

	private string told;

	private long toldAt;

	/// <summary>A message in the line at the bottom, for a few seconds.</summary>
	private void Tell(string text)
	{
		told = text;
		toldAt = capi.ElapsedMilliseconds;
		uiDirty = true;
	}

	/// <summary>The floor and the block grid follow the model.</summary>
	private void BoundsChanged()
	{
		EditBounds b = voxels.Bounds;
		if (!b.IsEmpty)
		{
			floor = Math.Min(floor, b.MinY);
			// A free model is placed from its corner, one from the world keeps the world's blocks.
			(view.GridX, view.GridY, view.GridZ) = aligned ? (0, 0, 0) : (b.MinX, b.MinY, b.MinZ);
		}
		view.FloorY = floor;
		ApplySlice();
		view.Touch();
		uiDirty = true;
	}

	// ------------------------------------------------------------------ saving and closing

	private void Save()
	{
		if (name == null)
		{
			SaveAsNew();
			return;
		}
		Write(name, false);
	}

	private void OpenPopup(GuiDialog p)
	{
		popup = p;
		OneTimeDialog.OpenAbove(capi, p, delegate
		{
			// The button's release goes to the popup, not here: without this the next press in the editor would be lost.
			if (drag == Drag.Panel && pressed == null)
			{
				drag = Drag.None;
			}
		});
	}

	private void SaveAsNew()
	{
		if (busy)
		{
			return;
		}
		if (voxels.Count == 0)
		{
			Tell(Lang.L("There is nothing to save: the model is empty.", "Сохранять нечего: модель пустая."));
			return;
		}
		TextInputPopup p = new TextInputPopup(capi, Lang.L("Name of the new model", "Название новой модели"), name != null ? ModelFiles.LeafOf(ModelFiles.UniqueName(name)) : job.NewName);
		p.OnSave = delegate (string text)
		{
			if (!string.IsNullOrWhiteSpace(text))
			{
				Write(text.Trim(), true);
			}
		};
		OpenPopup(p);
	}

	private void Write(string to, bool isNew)
	{
		if (busy)
		{
			return;
		}
		if (voxels.Count == 0)
		{
			Tell(Lang.L("There is nothing to save: the model is empty.", "Сохранять нечего: модель пустая."));
			return;
		}
		DropGhost();
		busy = true;
		busyText = Lang.L("Saving…", "Сохраняю…");
		uiDirty = true;
		object state = voxels.State;
		byte[][] palette = voxels.Palette;
		BackgroundWork.RunModel(capi, delegate
		{
			SourceVoxels src = voxels.ToSource();
			return job.Write(src, Distinct(palette, src.UsedColours()), to, isNew);
		}, delegate (string saved)
		{
			savedState = state;
			name = saved;
			EndBusy();
			Tell(string.Format(Lang.L("Saved: {0}", "Сохранено: {0}"), ModelFiles.LeafOf(saved)));
			job.Saved?.Invoke(saved, isNew);
		}, delegate (Exception e)
		{
			EndBusy();
			Tell(Lang.L("Save failed: ", "Не удалось сохранить: ") + e.Message);
		});
	}

	/// <summary>
	/// Two colours that came out equal are one colour after loading, and only one of their blocks would be left:
	/// the second one is moved by a shade nobody sees.
	/// </summary>
	internal static byte[][] Distinct(byte[][] palette, bool[] used)
	{
		byte[][] p = (byte[][])palette.Clone();
		HashSet<int> taken = new HashSet<int>();
		for (int i = 1; i < 256; i++)
		{
			if (!used[i])
			{
				continue;
			}
			byte[] c = p[i];
			static int Rgb(byte[] c) => c[0] << 16 | c[1] << 8 | c[2];
			for (int n = 1; !taken.Add(Rgb(c)); n++)
			{
				int k = n % 3, by = 1 + n / 3;
				c = new byte[4] { p[i][0], p[i][1], p[i][2], 255 };
				c[2 - k] = (byte)(c[2 - k] >= 128 ? c[2 - k] - by : c[2 - k] + by);
			}
			p[i] = new byte[4] { c[0], c[1], c[2], 255 };
		}
		return p;
	}

	private void AskClose()
	{
		if (busy)
		{
			return;
		}
		DropGhost();
		if (!Unsaved)
		{
			TryClose();
			return;
		}
		ConfirmPopup p = new ConfirmPopup(capi, Lang.L("Close the editor", "Закрыть редактор"),
			Lang.L("The model has changes that were not saved. Close without them?", "В модели есть несохранённые изменения. Закрыть без них?"),
			Lang.L("Don't save", "Не сохранять"), Lang.L("Back", "Назад"))
		{
			OnConfirm = () => TryClose()
		};
		OpenPopup(p);
	}

	public override void OnGuiClosed()
	{
		base.OnGuiClosed();
		if (closed)
		{
			return;
		}
		closed = true;
		popup?.TryClose();
		// The game keeps the contents of the last popup of a kind, and they would keep the model.
		if (popup is ConfirmPopup question)
		{
			question.OnConfirm = null;
		}
		else if (popup is TextInputPopup input)
		{
			input.OnSave = null;
		}
		popup = null;
		if (!busy)
		{
			Release();
		}
		job.Closed?.Invoke();
		MemoryRelease.Request(capi);
	}

	/// <summary>Lets go of the graphics card's memory (after a job that still used the model).</summary>
	private void Release()
	{
		view.Dispose();
		DisposePanels();
	}

	public override void Dispose()
	{
		if (!closed)
		{
			closed = true;
			Release();
		}
		base.Dispose();
	}
}
