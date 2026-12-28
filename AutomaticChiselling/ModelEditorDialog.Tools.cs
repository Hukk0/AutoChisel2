using System;
using System.Collections.Generic;
using Vintagestory.API.Client;

namespace AutomaticChiselling;

/// <summary>What the editor's tools do with the mouse, and the commands of its panels.</summary>
public sealed partial class ModelEditorDialog
{
	internal enum Tool { Attach, Erase, Paint, Marquee, Wand, Move, Pick }

	internal enum Shape { Voxel, Face, Box, Line, Stamp }

	internal enum Solid { Box, Cylinder, Ellipsoid, Pyramid, Cone }

	private Tool tool = Tool.Attach;

	private Shape shape = Shape.Voxel;

	private Solid solid = Solid.Box;

	/// <summary>The colour things are built and painted with.</summary>
	private byte colour;

	private readonly EditBrush brush;

	private int size = 1;

	private const int MostSize = 128;

	private bool round, flat, hollow;

	/// <summary>Face and wand: take voxels of any colour, not only the clicked one's.</summary>
	private bool anyColour;

	/// <summary>Face and wand: also what touches only at a corner.</summary>
	private bool corners;

	/// <summary>The wand takes every voxel of the colour, connected or not.</summary>
	private bool wholeColour;

	private EditPiece clipboard;

	private int floor;

	/// <summary>Drags that change up to this many voxels are shown as they will be; larger ones as a frame until the button is let go.</summary>
	private const long LiveVoxels = 1_500_000;

	private bool Builds => tool is Tool.Attach or Tool.Erase or Tool.Paint;

	private void SetTool(Tool t)
	{
		DropGhost();
		tool = t;
		uiDirty = true;
	}

	private void SetShape(Shape s)
	{
		DropGhost();
		shape = s;
		if (!Builds)
		{
			tool = Tool.Attach;
		}
		uiDirty = true;
	}

	private void Resize(int by)
	{
		size = Math.Clamp(size + by * (size >= 32 && by != 0 ? 4 : 1), 1, MostSize);
		uiDirty = true;
	}

	private void ToggleMirror(int axis)
	{
		brush.Mirror[axis] = !brush.Mirror[axis];
		if (brush.Mirror[axis])
		{
			// Through the middle of the model as it is now.
			EditBounds b = voxels.Bounds;
			brush.Mirror2[axis] = b.IsEmpty ? 15 : b.Min(axis) + b.Max(axis);
		}
		uiDirty = true;
	}

	private void ToggleThrough(int axis)
	{
		brush.Through[axis] = !brush.Through[axis];
		uiDirty = true;
	}

	// ------------------------------------------------------------------ the place under the mouse

	private struct Spot
	{
		public bool Ok, OnFloor;

		/// <summary>The voxel that was hit (on the floor: the place under the one to be built), and the way its side faces.</summary>
		public int X, Y, Z, NX, NY, NZ;

		public readonly int Axis => NX != 0 ? 0 : NY != 0 ? 1 : 2;

		public readonly int Sign => NX + NY + NZ;

		public readonly int this[int axis] => axis == 0 ? X : axis == 1 ? Y : Z;
	}

	private Spot Look(double mx, double my, bool before)
	{
		Spot s = default;
		view.Ray(mx, my, out double ox, out double oy, out double oz, out double dx, out double dy, out double dz);
		EditVoxels.Hit h = voxels.Cast(ox, oy, oz, dx, dy, dz, view.VisibleBounds, before);
		if (h.Found)
		{
			(s.Ok, s.X, s.Y, s.Z, s.NX, s.NY, s.NZ) = (true, h.X, h.Y, h.Z, h.NX, h.NY, h.NZ);
			return s;
		}
		// The floor is only there from above, and not endless.
		if (dy < -1e-6 && oy > floor)
		{
			double t = (floor - oy) / dy;
			double x = ox + dx * t, z = oz + dz * t;
			EditBounds b = voxels.Bounds;
			double more = 512.0 + (b.IsEmpty ? 0 : Math.Max(b.SizeX, b.SizeZ));
			if (b.IsEmpty)
			{
				b.Add(0, 0, 0, 15, 15, 15);
			}
			if (x > b.MinX - more && x < b.MaxX + more && z > b.MinZ - more && z < b.MaxZ + more)
			{
				(s.Ok, s.OnFloor, s.X, s.Y, s.Z, s.NY) = (true, true, (int)Math.Floor(x), floor - 1, (int)Math.Floor(z), 1);
			}
		}
		return s;
	}

	/// <summary>Whether the tool can work there: only building works on the floor.</summary>
	private bool Fits(in Spot s)
	{
		return s.Ok && (!s.OnFloor || tool == Tool.Attach);
	}

	/// <summary>The voxel the tool starts at: the free place in front when building, else the voxel itself.</summary>
	private (int x, int y, int z) Start(in Spot s)
	{
		return tool == Tool.Attach ? (s.X + s.NX, s.Y + s.NY, s.Z + s.NZ) : (s.X, s.Y, s.Z);
	}

	private void SetBrush()
	{
		brush.Mode = tool == Tool.Attach ? EditVoxels.Mode.Attach : tool == Tool.Erase ? EditVoxels.Mode.Erase : EditVoxels.Mode.Paint;
		brush.Colour = colour;
		if (tool != Tool.Erase)
		{
			used[colour] = true;
		}
	}

	/// <summary>The box of a voxel brush there: it stands on the side when building, goes in when erasing, and has the voxel in its middle when painting.</summary>
	private void BrushBox(in Spot s, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
	{
		var (cx, cy, cz) = Start(s);
		Span<int> lo = stackalloc int[3] { cx, cy, cz };
		Span<int> hi = stackalloc int[3] { cx, cy, cz };
		bool centred = tool == Tool.Paint || (tool == Tool.Erase && round);
		int outwards = tool == Tool.Attach ? s.Sign : -s.Sign;
		for (int a = 0; a < 3; a++)
		{
			if (a != s.Axis || (centred && !flat))
			{
				lo[a] -= (size - 1) / 2;
			}
			else if (!flat && outwards < 0)
			{
				lo[a] -= size - 1;
			}
			hi[a] = lo[a] + (flat && a == s.Axis ? 0 : size - 1);
		}
		(x0, y0, z0, x1, y1, z1) = (lo[0], lo[1], lo[2], hi[0], hi[1], hi[2]);
	}

	private void Stamp(in Spot s)
	{
		BrushBox(s, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
		if (round)
		{
			brush.Ball(x0, y0, z0, size, flat ? s.Axis : -1);
		}
		else
		{
			brush.Box(x0, y0, z0, x1, y1, z1);
		}
	}

	// ------------------------------------------------------------------ a drag

	private Spot from, last;

	private double lastX, lastY;

	/// <summary>How far the shape being drawn goes away from the side it started on; 0 = as its kind asks for.</summary>
	private int depth;

	private EditFace face;

	private EditPiece moving;

	private int movedX, movedY, movedZ;

	private bool live;

	private void ToolDown(double mx, double my)
	{
		DropGhost();
		(lastX, lastY) = (mx, my);
		depth = 0;
		from = default;
		live = true;
		if (Alt || tool == Tool.Pick)
		{
			PickColour(mx, my);
			return;
		}
		Spot s = Look(mx, my, false);
		if (tool == Tool.Marquee)
		{
			from.Ok = true;
			return;
		}
		if (tool == Tool.Wand)
		{
			if (s.Ok && !s.OnFloor)
			{
				Wand(s);
			}
			return;
		}
		if (tool == Tool.Move)
		{
			StartMove(s);
			return;
		}
		if (!Fits(s))
		{
			return;
		}
		if (shape == Shape.Stamp && clipboard == null)
		{
			Tell(Lang.L("Nothing copied yet: select a part and press Ctrl+C.", "Пока нечего штамповать: выделите часть и нажмите Ctrl+C."));
			return;
		}
		SetBrush();
		if (shape == Shape.Face)
		{
			face = EditTools.Face(voxels, new EditVoxels.Hit { Found = true, X = s.X, Y = s.Y, Z = s.Z, NX = s.NX, NY = s.NY, NZ = s.NZ }, anyColour, corners, view.VisibleBounds);
			if (s.OnFloor)
			{
				face = null;
				return;
			}
			if (face.Cut)
			{
				Tell(Lang.L("The side is very large: only a part of it was taken.", "Грань очень большая: взята только часть."));
			}
			depth = 1;
			live = face.Count <= 200_000;
		}
		from = last = s;
		voxels.Begin();
		if (shape == Shape.Voxel)
		{
			Stamp(s);
		}
		else
		{
			Draw(mx, my);
		}
	}

	private void ToolMove(double mx, double my)
	{
		if (Alt && !voxels.InStep && !from.Ok)
		{
			PickColour(mx, my);
			return;
		}
		if (!from.Ok)
		{
			return;
		}
		if (tool == Tool.Marquee)
		{
			(lastX, lastY) = (mx, my);
			uiDirty = true;
			return;
		}
		if (tool == Tool.Move)
		{
			MoveTo(mx, my);
			return;
		}
		if (shape != Shape.Voxel)
		{
			Draw(mx, my);
			return;
		}
		// The mouse may have jumped far: the places in between are looked at too.
		double way = Math.Sqrt((mx - lastX) * (mx - lastX) + (my - lastY) * (my - lastY));
		int steps = Math.Clamp((int)(way / 6.0), 1, 48);
		for (int i = 1; i <= steps; i++)
		{
			double k = (double)i / steps;
			Spot s = Look(lastX + (mx - lastX) * k, lastY + (my - lastY) * k, true);
			if (!Fits(s) || (s.X == last.X && s.Y == last.Y && s.Z == last.Z && s.NX == last.NX && s.NY == last.NY && s.NZ == last.NZ))
			{
				continue;
			}
			Spot a = last;
			if (a.Ok && a.NX == s.NX && a.NY == s.NY && a.NZ == s.NZ && a[s.Axis] == s[s.Axis])
			{
				// On the same side: without gaps.
				brush.Line(a.X, a.Y, a.Z, s.X, s.Y, s.Z, (x, y, z) =>
				{
					if (x != a.X || y != a.Y || z != a.Z)
					{
						Stamp(new Spot { Ok = true, X = x, Y = y, Z = z, NX = a.NX, NY = a.NY, NZ = a.NZ });
					}
				});
			}
			else
			{
				Stamp(s);
			}
			last = s;
		}
		(lastX, lastY) = (mx, my);
	}

	private void ToolWheel(int by, double mx, double my)
	{
		if (!from.Ok || !voxels.InStep || shape is Shape.Voxel or Shape.Line or Shape.Stamp || tool == Tool.Move)
		{
			return;
		}
		depth = Math.Clamp((depth == 0 ? Depth(last) : depth) + by, 1, 4096);
		wheeled = true;
		Draw(mx, my);
	}

	/// <summary>The height was set with the wheel: the mouse no longer changes it.</summary>
	private bool wheeled;

	private void ToolUp(double mx, double my)
	{
		wheeled = false;
		if (tool == Tool.Marquee && from.Ok)
		{
			from.Ok = false;
			Marquee(dragX - viewX, dragY - viewY, mx, my);
			return;
		}
		if (tool == Tool.Move)
		{
			EndMove();
			return;
		}
		if (!voxels.InStep)
		{
			from.Ok = false;
			return;
		}
		from.Ok = false;
		if (live)
		{
			voxels.End();
			BoundsChanged();
			face = null;
			return;
		}
		// Too large to be shown while the mouse moved: now it is built.
		voxels.Cancel();
		Spot a = from, b = last;
		EditFace f = face;
		int d = depth;
		face = null;
		Change(Lang.L("Working…", "Строю…"), () => Apply(a, b, f, d));
	}

	private void ToolCancel()
	{
		from.Ok = false;
		face = null;
		moving = null;
		wheeled = false;
		if (voxels.InStep)
		{
			voxels.Cancel();
		}
		view.Touch();
	}

	/// <summary>Shapes other than the plain brush: drawn anew from the start of the drag each time.</summary>
	private void Draw(double mx, double my)
	{
		if (shape == Shape.Face)
		{
			if (!wheeled && tool != Tool.Paint)
			{
				depth = 1 + Math.Max(0, (int)Math.Round(Along(mx, my, from, tool == Tool.Attach ? 1 : -1)));
			}
			live = face.Count * depth <= LiveVoxels;
		}
		else if (shape == Shape.Box)
		{
			Spot s = OnPlane(mx, my);
			if (Shift)
			{
				Square(ref s);
			}
			last = s;
			Corners(from, last, depth, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
			live = (x1 - x0 + 1L) * (y1 - y0 + 1L) * (z1 - z0 + 1L) <= LiveVoxels;
		}
		else
		{
			Spot s = Look(mx, my, true);
			if (Fits(s))
			{
				last = s;
			}
			live = true;
		}
		voxels.Revert();
		if (live)
		{
			Apply(from, last, face, depth);
		}
		uiDirty = true;
	}

	private void Apply(Spot a, Spot b, EditFace f, int d)
	{
		if (shape == Shape.Face)
		{
			if (tool == Tool.Attach)
			{
				f.Draw(brush, 1, d);
			}
			else
			{
				f.Draw(brush, 0, -(tool == Tool.Paint ? 0 : d - 1));
			}
			return;
		}
		if (shape == Shape.Line)
		{
			var (ax, ay, az) = (a.X, a.Y, a.Z);
			brush.Line(ax, ay, az, b.X, b.Y, b.Z, (x, y, z) => Stamp(new Spot { Ok = true, X = x, Y = y, Z = z, NX = a.NX, NY = a.NY, NZ = a.NZ }));
			return;
		}
		if (shape == Shape.Stamp)
		{
			PlaceStamp(b);
			return;
		}
		Corners(a, b, d, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
		switch (solid)
		{
		case Solid.Box:
			brush.Block(x0, y0, z0, x1, y1, z1, hollow);
			break;
		case Solid.Cylinder:
			brush.Ellipsoid(x0, y0, z0, x1, y1, z1, a.Axis, hollow);
			break;
		case Solid.Ellipsoid:
			brush.Ellipsoid(x0, y0, z0, x1, y1, z1, -1, hollow);
			break;
		default:
			brush.Pyramid(x0, y0, z0, x1, y1, z1, solid == Solid.Cone);
			break;
		}
	}

	/// <summary>Where the mouse is on the plane the drag started on.</summary>
	private Spot OnPlane(double mx, double my)
	{
		view.Ray(mx, my, out double ox, out double oy, out double oz, out double dx, out double dy, out double dz);
		int a = from.Axis;
		double plane = from[a] + (from.Sign > 0 ? 1.0 : 0.0);
		double o = a == 0 ? ox : a == 1 ? oy : oz, d = a == 0 ? dx : a == 1 ? dy : dz;
		double t = Math.Abs(d) < 1e-6 ? -1.0 : (plane - o) / d;
		if (t <= 0.0)
		{
			return last;
		}
		const double lim = EditVoxels.Limit - 1;
		Spot s = from;
		int At(double v) => (int)Math.Floor(Math.Clamp(v, -lim, lim));
		s.X = a == 0 ? from.X : At(ox + dx * t);
		s.Y = a == 1 ? from.Y : At(oy + dy * t);
		s.Z = a == 2 ? from.Z : At(oz + dz * t);
		return s;
	}

	/// <summary>Both sides of the frame as long as the longer one.</summary>
	private void Square(ref Spot s)
	{
		int dx = s.X - from.X, dy = s.Y - from.Y, dz = s.Z - from.Z;
		int n = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
		int a = from.Axis;
		s.X = a == 0 ? s.X : from.X + (dx < 0 ? -n : n);
		s.Y = a == 1 ? s.Y : from.Y + (dy < 0 ? -n : n);
		s.Z = a == 2 ? s.Z : from.Z + (dz < 0 ? -n : n);
	}

	private int Depth(in Spot b)
	{
		if (shape != Shape.Box || solid is Solid.Box or Solid.Cylinder)
		{
			return 1;
		}
		int sx = Math.Abs(b.X - from.X) + 1, sy = Math.Abs(b.Y - from.Y) + 1, sz = Math.Abs(b.Z - from.Z) + 1;
		int least = from.Axis == 0 ? Math.Min(sy, sz) : from.Axis == 1 ? Math.Min(sx, sz) : Math.Min(sx, sy);
		return solid == Solid.Ellipsoid ? least : (least + 1) / 2;
	}

	private void Corners(Spot a, Spot b, int d, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1)
	{
		var (ax, ay, az) = Start(a);
		var (bx, by, bz) = Start(b);
		if (d == 0)
		{
			d = Depth(b);
		}
		int away = (tool == Tool.Attach ? a.Sign : -a.Sign) * (d - 1);
		bx += a.Axis == 0 ? away : 0;
		by += a.Axis == 1 ? away : 0;
		bz += a.Axis == 2 ? away : 0;
		(x0, x1) = (Math.Min(ax, bx), Math.Max(ax, bx));
		(y0, y1) = (Math.Min(ay, by), Math.Max(ay, by));
		(z0, z1) = (Math.Min(az, bz), Math.Max(az, bz));
	}

	/// <summary>How many voxels the mouse was moved along the way a side faces (<paramref name="sign"/> -1: into it).</summary>
	private double Along(double mx, double my, in Spot s, int sign)
	{
		var (ax, ay, _) = view.Project(s.X + 0.5, s.Y + 0.5, s.Z + 0.5);
		var (bx, by, _) = view.Project(s.X + 0.5 + s.NX * sign, s.Y + 0.5 + s.NY * sign, s.Z + 0.5 + s.NZ * sign);
		double ux = bx - ax, uy = by - ay, l = ux * ux + uy * uy;
		double dx = mx - (dragX - viewX), dy = my - (dragY - viewY);
		double px = view.PixelsPerVoxel;
		// Seen straight on, the side has no direction on the screen: up is out.
		return l < px * px * 0.03 ? -dy / Math.Max(4.0, px) : (dx * ux + dy * uy) / l;
	}

	// ------------------------------------------------------------------ moving the selection

	private void StartMove(in Spot s)
	{
		if (voxels.Selection == null)
		{
			Tell(Lang.L("Select what to move first: frame (M) or wand (N).", "Сначала выделите, что двигать: рамка (M) или палочка (N)."));
			return;
		}
		moving = EditTools.Extract(voxels, voxels.Selection);
		if (moving.IsEmpty)
		{
			moving = null;
			return;
		}
		from = s;
		if (!s.Ok || s.OnFloor || !voxels.Selection.Has(s.X, s.Y, s.Z))
		{
			// Not grabbed by a voxel: it moves along the plane that faces the eye most.
			from.Ok = true;
			(from.X, from.Y, from.Z) = ((moving.MinX + moving.MaxX) / 2, (moving.MinY + moving.MaxY) / 2, (moving.MinZ + moving.MaxZ) / 2);
			view.Ray(viewW / 2.0, viewH / 2.0, out _, out _, out _, out double dx, out double dy, out double dz);
			double ax = Math.Abs(dx), ay = Math.Abs(dy), az = Math.Abs(dz);
			(from.NX, from.NY, from.NZ) = ax > ay && ax > az ? (-Math.Sign(dx), 0, 0) : ay > az ? (0, -Math.Sign(dy), 0) : (0, 0, -Math.Sign(dz));
		}
		last = from;
		grab = OnPlane(lastX, lastY);
		movedX = movedY = movedZ = 0;
		live = moving.Count <= LiveVoxels / 3;
		voxels.Begin();
	}

	private Spot grab;

	private void MoveTo(double mx, double my)
	{
		if (moving == null)
		{
			return;
		}
		int dx, dy, dz;
		if (Shift)
		{
			int n = (int)Math.Round(Along(mx, my, from, 1));
			(dx, dy, dz) = (from.NX * n, from.NY * n, from.NZ * n);
		}
		else
		{
			Spot s = OnPlane(mx, my);
			(dx, dy, dz) = (s.X - grab.X, s.Y - grab.Y, s.Z - grab.Z);
		}
		if (dx == movedX && dy == movedY && dz == movedZ)
		{
			return;
		}
		(movedX, movedY, movedZ) = (dx, dy, dz);
		if (live)
		{
			voxels.Revert();
			TryMove(moving, dx, dy, dz);
		}
		uiDirty = true;
	}

	private void TryMove(EditPiece p, int dx, int dy, int dz)
	{
		try
		{
			EditTools.Move(voxels, voxels.Selection, p, dx, dy, dz);
		}
		catch (InvalidOperationException e)
		{
			Tell(e.Message);
		}
	}

	private void EndMove()
	{
		EditPiece p = moving;
		moving = null;
		from.Ok = false;
		if (p == null)
		{
			return;
		}
		if (live)
		{
			voxels.End();
			BoundsChanged();
			return;
		}
		voxels.Cancel();
		var (dx, dy, dz) = (movedX, movedY, movedZ);
		if ((dx | dy | dz) != 0)
		{
			Change(Lang.L("Moving…", "Перемещаю…"), () => EditTools.Move(voxels, voxels.Selection, p, dx, dy, dz));
		}
	}

	/// <summary>Arrow keys: along the axes that look like left, right, forward and back from here; PageUp and PageDown: up and down.</summary>
	private void Nudge(GlKeys key, int by)
	{
		if (key is GlKeys.PageUp or GlKeys.PageDown)
		{
			MoveBy(0, key == GlKeys.PageUp ? by : -by, 0);
			return;
		}
		// Right on the screen is (-cos yaw, sin yaw) in x and z.
		double rx = -Math.Cos(view.Yaw), rz = Math.Sin(view.Yaw);
		(int x, int z) right = Math.Abs(rx) >= Math.Abs(rz) ? (Math.Sign(rx), 0) : (0, Math.Sign(rz));
		(int x, int z) ahead = (right.z, -right.x);
		// Forward is away from the eye.
		if (ahead.x * Math.Sin(view.Yaw) + ahead.z * Math.Cos(view.Yaw) < 0.0)
		{
			ahead = (-ahead.x, -ahead.z);
		}
		var (dx, dz) = key switch
		{
			GlKeys.Right => right,
			GlKeys.Left => (-right.x, -right.z),
			GlKeys.Up => ahead,
			_ => (-ahead.x, -ahead.z)
		};
		MoveBy(dx * by, 0, dz * by);
	}

	private void MoveBy(int dx, int dy, int dz)
	{
		EditSelection s = voxels.Selection;
		if (s == null)
		{
			Tell(Lang.L("Select what to move first: frame (M) or wand (N).", "Сначала выделите, что двигать: рамка (M) или палочка (N)."));
			return;
		}
		Change(Lang.L("Moving…", "Перемещаю…"), () => EditTools.Move(voxels, s, EditTools.Extract(voxels, s), dx, dy, dz));
	}

	// ------------------------------------------------------------------ colour picker, wand, frame

	private void PickColour(double mx, double my)
	{
		Spot s = Look(mx, my, false);
		if (s.Ok && !s.OnFloor)
		{
			SetColour(voxels.Get(s.X, s.Y, s.Z));
		}
	}

	/// <summary>How a new selection goes together with the present one: Shift adds, Ctrl (or Shift and Alt) takes away.</summary>
	private Func<EditSelection, EditSelection> Joined()
	{
		bool remove = Ctrl || (Shift && Alt), add = Shift && !remove;
		EditSelection now = voxels.Selection;
		return s => remove ? EditSelection.Join(now, s, true) : add ? EditSelection.Join(now, s, false) : s;
	}

	private void Wand(Spot s)
	{
		Func<EditSelection, EditSelection> join = Joined();
		EditBounds clip = view.Clip;
		bool any = anyColour, corner = corners, whole = wholeColour;
		Change(Lang.L("Selecting…", "Выделяю…"), () => voxels.Select(join(whole
			? EditTools.OfColour(voxels, voxels.Get(s.X, s.Y, s.Z), clip)
			: EditTools.Connected(voxels, s.X, s.Y, s.Z, any, corner, clip))));
	}

	private void Marquee(double x0, double y0, double x1, double y1)
	{
		if (Math.Abs(x1 - x0) < 3.0 && Math.Abs(y1 - y0) < 3.0)
		{
			// A click beside everything drops the selection.
			if (!Shift && !Ctrl)
			{
				SelectNone();
			}
			return;
		}
		Func<EditSelection, EditSelection> join = Joined();
		Func<double, double, double, int> outside = view.Outside(Math.Min(x0, x1), Math.Min(y0, y1), Math.Max(x0, x1), Math.Max(y0, y1));
		EditBounds clip = view.Clip;
		Change(Lang.L("Selecting…", "Выделяю…"), () => voxels.Select(join(EditTools.Inside(voxels, outside, clip))));
	}

	// ------------------------------------------------------------------ hovering

	/// <summary>The stamp is shown in the model itself while the mouse is over it: a change that is never finished.</summary>
	private bool ghost;

	private Spot ghostAt;

	private void DropGhost()
	{
		if (ghost)
		{
			ghost = false;
			voxels.Cancel();
		}
	}

	private Spot hover;

	private (int, int, int, int, int, int, int, bool, bool, bool) faceFor;

	private EditFace hoverFace;

	/// <summary>Frames, grids and the brush over the model.</summary>
	private void Hover()
	{
		double mx = capi.Input.MouseX - viewX, my = capi.Input.MouseY - viewY;
		bool here = !PopupOpen && drag is Drag.None or Drag.Tool && InView(mx + viewX, my + viewY) && !(drag == Drag.None && OverOptions(mx + viewX, my + viewY));
		// Picking a colour needs no brush.
		bool picking = Alt || tool == Tool.Pick;
		Spot s = here ? Look(mx, my, voxels.InStep) : default;
		if (drag == Drag.None)
		{
			if (shape == Shape.Stamp && Builds && !picking && clipboard != null && clipboard.Count <= LiveVoxels / 3 && Fits(s))
			{
				if (!ghost || s.X != ghostAt.X || s.Y != ghostAt.Y || s.Z != ghostAt.Z || s.Axis != ghostAt.Axis || s.Sign != ghostAt.Sign)
				{
					if (ghost)
					{
						voxels.Revert();
					}
					else
					{
						voxels.Begin();
						ghost = true;
					}
					ghostAt = s;
					SetBrush();
					PlaceStamp(s);
				}
			}
			else
			{
				DropGhost();
			}
		}
		int now = HashCode.Combine(HashCode.Combine(s.Ok, s.X, s.Y, s.Z, s.NX, s.NY, s.NZ), HashCode.Combine(tool, shape, size, round, flat, picking, drag, depth),
			HashCode.Combine(last.X, last.Y, last.Z, live, voxels.Version, movedX, movedY, movedZ), HashCode.Combine(brush.Mirror[0], brush.Mirror[1], brush.Mirror[2], anyColour, corners, solid));
		if (now == overlayFor)
		{
			return;
		}
		overlayFor = now;
		if (!s.Equals(hover))
		{
			hover = s;
			hintDirty = true;
		}
		view.ClearOverlay();
		DrawFrames();
		const uint Gold = 0xFACC66FF, GoldFill = 0xFACC6638, Red = 0xFF7A66FF;
		uint line = tool == Tool.Erase ? Red : Gold;
		const double e = 0.03;
		if (drag == Drag.Tool && voxels.InStep)
		{
			if (tool == Tool.Move)
			{
				if (moving != null)
				{
					view.WireBox(moving.MinX + movedX - e, moving.MinY + movedY - e, moving.MinZ + movedZ - e,
						moving.MaxX + movedX + 1 + e, moving.MaxY + movedY + 1 + e, moving.MaxZ + movedZ + 1 + e, Gold);
				}
			}
			else if (shape == Shape.Box)
			{
				Corners(from, last, depth, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
				view.WireBox(x0 - e, y0 - e, z0 - e, x1 + 1 + e, y1 + 1 + e, z1 + 1 + e, line);
				if (!live)
				{
					view.SolidBox(x0, y0, z0, x1 + 1, y1 + 1, z1 + 1, GoldFill);
				}
			}
			else if (shape == Shape.Face && !live)
			{
				ShowFace(face, (tool == Tool.Attach ? depth : -depth + 1) * 1.0, line, GoldFill);
			}
			return;
		}
		if (drag != Drag.None || !s.Ok)
		{
			return;
		}
		if (picking || !Builds)
		{
			if (!s.OnFloor && tool != Tool.Marquee)
			{
				view.WireBox(s.X - e, s.Y - e, s.Z - e, s.X + 1 + e, s.Y + 1 + e, s.Z + 1 + e, 0xFFFFFFFF);
			}
			return;
		}
		if (!Fits(s))
		{
			return;
		}
		if (shape == Shape.Face)
		{
			if (s.OnFloor)
			{
				return;
			}
			var key = (s.X, s.Y, s.Z, s.NX, s.NY, s.NZ, voxels.Version, anyColour, corners, true);
			if (hoverFace == null || !key.Equals(faceFor))
			{
				faceFor = key;
				// A large side is only looked at when it is clicked; the part around the mouse shows what is meant.
				EditBounds b = view.VisibleBounds;
				const int around = 48;
				EditBounds near = new EditBounds
				{
					MinX = Math.Max(b.MinX, s.X - around), MinY = Math.Max(b.MinY, s.Y - around), MinZ = Math.Max(b.MinZ, s.Z - around),
					MaxX = Math.Min(b.MaxX, s.X + around), MaxY = Math.Min(b.MaxY, s.Y + around), MaxZ = Math.Min(b.MaxZ, s.Z + around)
				};
				hoverFace = EditTools.Face(voxels, new EditVoxels.Hit { Found = true, X = s.X, Y = s.Y, Z = s.Z, NX = s.NX, NY = s.NY, NZ = s.NZ }, anyColour, corners, near);
			}
			ShowFace(hoverFace, 0.0, line, GoldFill);
			return;
		}
		if (shape == Shape.Stamp)
		{
			if (clipboard != null)
			{
				StampAt(s, out int px, out int py, out int pz);
				view.WireBox(clipboard.MinX + px - e, clipboard.MinY + py - e, clipboard.MinZ + pz - e,
					clipboard.MaxX + px + 1 + e, clipboard.MaxY + py + 1 + e, clipboard.MaxZ + pz + 1 + e, line);
			}
			return;
		}
		int keep = size;
		if (shape == Shape.Box)
		{
			size = 1;
		}
		BrushBox(s, out int bx0, out int by0, out int bz0, out int bx1, out int by1, out int bz1);
		size = keep;
		view.WireBox(bx0 - e, by0 - e, bz0 - e, bx1 + 1 + e, by1 + 1 + e, bz1 + 1 + e, line);
	}

	private int overlayFor;

	private void ShowFace(EditFace f, double away, uint line, uint fill)
	{
		double at = f.Layer + (f.Sign > 0 ? 1.0 : 0.0) + f.Sign * (away + 0.02);
		int n = 0;
		foreach (var (u, v0, v1) in f.Rows)
		{
			if (++n > 4000)
			{
				break;
			}
			double l = v1 - v0 + 1;
			switch (f.Axis)
			{
			case 0:
				view.Plane(at, u, v0, 0, 1, 0, 0, 0, l, line & 0xFFFFFF00 | 0x60);
				break;
			case 1:
				view.Plane(u, at, v0, 1, 0, 0, 0, 0, l, line & 0xFFFFFF00 | 0x60);
				break;
			default:
				view.Plane(u, v0, at, 1, 0, 0, 0, l, 0, line & 0xFFFFFF00 | 0x60);
				break;
			}
		}
	}

	/// <summary>The frame around the model and the mirror planes.</summary>
	private void DrawFrames()
	{
		EditBounds b = view.VisibleBounds;
		if (b.IsEmpty)
		{
			return;
		}
		if (showFrame)
		{
			view.WireBox(b.MinX, b.MinY, b.MinZ, b.MaxX + 1, b.MaxY + 1, b.MaxZ + 1, 0xE0DCD048);
		}
		uint[] colours = { 0xE66B61FF, 0x85CC6BFF, 0x73A3F2FF };
		for (int a = 0; a < 3; a++)
		{
			if (!brush.Mirror[a])
			{
				continue;
			}
			double at = (brush.Mirror2[a] + 1) / 2.0, m = 2.0;
			double x0 = b.MinX - m, y0 = b.MinY - m, z0 = b.MinZ - m, sx = b.SizeX + 2 * m, sy = b.SizeY + 2 * m, sz = b.SizeZ + 2 * m;
			uint fill = colours[a] & 0xFFFFFF00 | 0x18;
			if (a == 0)
			{
				view.Plane(at, y0, z0, 0, sy, 0, 0, 0, sz, fill);
				view.WireBox(at, y0, z0, at, y0 + sy, z0 + sz, colours[a]);
			}
			else if (a == 1)
			{
				view.Plane(x0, at, z0, sx, 0, 0, 0, 0, sz, fill);
				view.WireBox(x0, at, z0, x0 + sx, at, z0 + sz, colours[a]);
			}
			else
			{
				view.Plane(x0, y0, at, sx, 0, 0, 0, sy, 0, fill);
				view.WireBox(x0, y0, at, x0 + sx, y0 + sy, at, colours[a]);
			}
		}
	}

	private bool showFrame = true;

	// ------------------------------------------------------------------ stamp and clipboard

	/// <summary>How far the copied part is moved to stand on a side, its middle under the mouse.</summary>
	private void StampAt(in Spot s, out int dx, out int dy, out int dz)
	{
		var (cx, cy, cz) = Start(s);
		EditPiece p = clipboard;
		int outwards = tool == Tool.Attach ? s.Sign : -s.Sign, along = s.Axis;
		int Off(int axis, int at, int lo, int hi) => axis != along ? at - lo - (hi - lo) / 2 : outwards > 0 ? at - lo : at - hi;
		dx = Off(0, cx, p.MinX, p.MaxX);
		dy = Off(1, cy, p.MinY, p.MaxY);
		dz = Off(2, cz, p.MinZ, p.MaxZ);
	}

	private void PlaceStamp(in Spot s)
	{
		StampAt(s, out int dx, out int dy, out int dz);
		EditPiece p = EditTools.Shift(clipboard, dx, dy, dz);
		foreach (long key in p.Cells.Keys)
		{
			EditVoxels.Unkey(key, out int cx, out int cy, out int cz);
			if (Math.Max(Math.Abs(cx), Math.Max(Math.Abs(cy), Math.Abs(cz))) >= EditVoxels.Limit >> 4)
			{
				return;
			}
		}
		// Its own colours when it is built, the chosen one when it is a stencil for painting.
		voxels.Place(p, brush.Mode, tool == Tool.Paint ? colour : (byte)0);
		for (int m = 1; m < 8; m++)
		{
			if (((m & 1) != 0 && !brush.Mirror[0]) || ((m & 2) != 0 && !brush.Mirror[1]) || ((m & 4) != 0 && !brush.Mirror[2]))
			{
				continue;
			}
			EditPiece q = p;
			for (int a = 0; a < 3; a++)
			{
				if ((m & 1 << a) != 0)
				{
					// Turned over, c is at -1 - c; it belongs at Mirror2 - c.
					int by = brush.Mirror2[a] + 1;
					q = EditTools.Shift(EditTools.Flip(q, a), a == 0 ? by : 0, a == 1 ? by : 0, a == 2 ? by : 0);
				}
			}
			voxels.Place(q, brush.Mode, tool == Tool.Paint ? colour : (byte)0);
		}
	}

	private void Copy()
	{
		if (voxels.Selection == null && voxels.Count > 50_000_000)
		{
			Tell(Lang.L("Select a part first: the whole model is too large to copy.", "Сначала выделите часть: вся модель слишком большая для копирования."));
			return;
		}
		DropGhost();
		EditPiece p = EditTools.Extract(voxels, voxels.Selection);
		if (p.IsEmpty)
		{
			return;
		}
		clipboard = p;
		Tell(string.Format(Lang.L("Copied: {0:N0} voxels. Ctrl+V puts them back, the stamp (P) puts them anywhere.", "Скопировано вокселей: {0:N0}. Ctrl+V вставит на то же место, штамп (P) — куда угодно."), p.Count));
	}

	private void Cut()
	{
		if (voxels.Selection == null)
		{
			Tell(Lang.L("Nothing is selected.", "Ничего не выделено."));
			return;
		}
		Copy();
		DeleteSelected();
	}

	private void Paste()
	{
		EditPiece p = clipboard;
		if (p == null)
		{
			Tell(Lang.L("Nothing copied yet.", "Пока ничего не скопировано."));
			return;
		}
		Change(Lang.L("Pasting…", "Вставляю…"), delegate
		{
			voxels.Place(p, EditVoxels.Mode.Replace);
			voxels.Select(EditTools.Marks(p));
		}, () => SetTool(Tool.Move));
	}

	private void TurnClipboard(int axis)
	{
		if (clipboard != null)
		{
			DropGhost();
			clipboard = EditTools.Quarter(clipboard, axis);
			overlayFor = 0;
		}
	}

	// ------------------------------------------------------------------ commands

	private void Undo()
	{
		DropGhost();
		voxels.Undo();
		BoundsChanged();
	}

	private void Redo()
	{
		DropGhost();
		voxels.Redo();
		BoundsChanged();
	}

	private void SelectAll()
	{
		EditBounds clip = view.Clip;
		Change(Lang.L("Selecting…", "Выделяю…"), () => voxels.Select(EditTools.Everything(voxels, clip)));
	}

	private void SelectNone()
	{
		if (voxels.Selection != null)
		{
			Change("", () => voxels.Select(null), quick: true);
		}
	}

	private void SelectInverse()
	{
		EditBounds clip = view.Clip;
		EditSelection s = voxels.Selection;
		Change(Lang.L("Selecting…", "Выделяю…"), () => voxels.Select(EditTools.Inverse(voxels, s, clip)));
	}

	private void SelectColour()
	{
		EditBounds clip = view.Clip;
		byte c = colour;
		Func<EditSelection, EditSelection> join = Joined();
		Change(Lang.L("Selecting…", "Выделяю…"), () => voxels.Select(join(EditTools.OfColour(voxels, c, clip))));
	}

	private void DeleteSelected()
	{
		EditSelection s = voxels.Selection;
		if (s == null)
		{
			Tell(Lang.L("Nothing is selected.", "Ничего не выделено."));
			return;
		}
		Change(Lang.L("Deleting…", "Удаляю…"), delegate
		{
			EditTools.Remove(voxels, s);
			voxels.Select(null);
		});
	}

	private void FillColour()
	{
		byte c = colour;
		used[c] = true;
		EditSelection s = voxels.Selection;
		Change(Lang.L("Painting…", "Крашу…"), () => EditTools.Map(voxels, s, _ => c));
	}

	private void TurnModel(int axis)
	{
		Change(Lang.L("Turning…", "Поворачиваю…"), () => EditTools.Transform(voxels, p => EditTools.Quarter(p, axis)));
	}

	private void FlipModel(int axis)
	{
		Change(Lang.L("Mirroring…", "Отражаю…"), () => EditTools.Transform(voxels, p => EditTools.Flip(p, axis)));
	}

	private void ScaleModel(bool up)
	{
		if (up && voxels.Count > 400_000_000)
		{
			Tell(Lang.L("That would be too large.", "Так модель станет слишком большой."));
			return;
		}
		Change(Lang.L("Scaling…", "Меняю размер…"), () => EditTools.Transform(voxels, up ? EditTools.Double : EditTools.Half, onFloor: true));
	}

	private void Repeat(int axis, bool mirrored)
	{
		Change(Lang.L("Copying…", "Копирую…"), () => EditTools.Repeat(voxels, axis, mirrored));
	}

	private void Reshape(EditTools.Reshape how)
	{
		Change(Lang.L("Working…", "Считаю…"), () => EditTools.Change(voxels, how));
	}

	private void FillInside()
	{
		byte c = colour;
		long filled = 0;
		Change(Lang.L("Filling…", "Заполняю…"), () => filled = EditTools.FillInside(voxels, c), delegate
		{
			if (filled > 0)
			{
				used[c] = true;
			}
			Tell(filled == 0 ? Lang.L("There are no closed hollows inside.", "Замкнутых пустот внутри нет.")
				: string.Format(Lang.L("Filled: {0:N0} voxels.", "Заполнено вокселей: {0:N0}."), filled));
		});
	}

	// ------------------------------------------------------------------ the slice

	/// <summary>The hidden layers on every axis, counted from both ends of the model.</summary>
	private readonly int[] cutLo = new int[3], cutHi = new int[3];

	private void ApplySlice()
	{
		EditBounds b = voxels.Bounds, c = EditBrush.NoClip;
		if (!b.IsEmpty)
		{
			int[] lo = new int[3], hi = new int[3];
			for (int a = 0; a < 3; a++)
			{
				int n = b.Max(a) - b.Min(a);
				cutLo[a] = Math.Clamp(cutLo[a], 0, n);
				cutHi[a] = Math.Clamp(cutHi[a], 0, n - cutLo[a]);
				lo[a] = cutLo[a] > 0 ? b.Min(a) + cutLo[a] : -EditVoxels.Limit;
				hi[a] = cutHi[a] > 0 ? b.Max(a) - cutHi[a] : EditVoxels.Limit;
			}
			c = new EditBounds { MinX = lo[0], MinY = lo[1], MinZ = lo[2], MaxX = hi[0], MaxY = hi[1], MaxZ = hi[2] };
		}
		view.Clip = c;
		brush.Clip = c;
		overlayFor = 0;
	}

	private void ResetSlice()
	{
		Array.Clear(cutLo);
		Array.Clear(cutHi);
		ApplySlice();
	}

	// ------------------------------------------------------------------ colours

	/// <summary>Colours the model has (or had): the others are shown smaller.</summary>
	private readonly bool[] used = new bool[256];

	private void SetColour(byte c)
	{
		if (c == 0)
		{
			return;
		}
		if (voxels.Palette[c][3] == 0 && !used[c])
		{
			// An empty place: a new colour, at first like the present one.
			byte[] now = voxels.Palette[colour];
			Change("", () => voxels.SetColour(c, now[0], now[1], now[2]), quick: true);
		}
		colour = c;
		hueKept = -1.0;
		uiDirty = true;
	}
}
