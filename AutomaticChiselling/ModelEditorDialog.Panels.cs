using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace AutomaticChiselling;

/// <summary>
/// The editor's panels: tools on the left with the palette below them, commands on the right, options of the present tool under the
/// picture. They are laid out anew when something changed and drawn into one texture each; solid icons, flat fields.
/// </summary>
public sealed partial class ModelEditorDialog
{
	private enum Kind { Button, Header, Label, Palette, Shade, Hue, Range }

	private sealed class Item
	{
		public Kind Kind;

		/// <summary>In units, from the panel's corner.</summary>
		public double X, Y, W, H;

		public string Text = "", Hint = "";

		public Action<Context, double, double, double> Icon;

		/// <summary>Switched on; can be clicked.</summary>
		public bool On, Enabled = true;

		public Action Click;

		/// <summary>Range: the axis.</summary>
		public int Tag;

		/// <summary>Label: 0 = left, 1 = centred, 2 = right.</summary>
		public int Align;
	}

	private sealed class Panel
	{
		public double X, Y, W, H;

		public readonly List<Item> Items = new List<Item>();

		public LoadedTexture Tex;

		public int Drawn;
	}

	private readonly Panel top = new Panel(), left = new Panel(), right = new Panel(), options = new Panel(), hints = new Panel();

	private Panel[] Panels => new[] { top, left, right, options, hints };

	private bool uiDirty = true, hintDirty = true;

	private int laidOutFor;

	private Item hoverItem;

	private const double Row = 24.0, Gap = 2.0;

	private void DisposePanels()
	{
		foreach (Panel p in Panels)
		{
			p.Tex?.Dispose();
			p.Tex = null;
		}
	}

	// ------------------------------------------------------------------ layout

	private static Item Button(string text, string hint, Action click, bool on = false, bool enabled = true, Action<Context, double, double, double> icon = null)
	{
		return new Item { Kind = Kind.Button, Text = text, Hint = hint, Click = click, On = on, Enabled = enabled, Icon = icon };
	}

	/// <summary>A row of buttons, each as wide as its text asks for; returns where the next row starts.</summary>
	private static double Line(Panel p, double x, double y, double w, double h, params Item[] items)
	{
		// Pictures and single letters: all alike.
		static double Share(Item i) => Math.Max(3.0, i.Text.Length) + 2.0;
		double all = 0.0;
		foreach (Item i in items)
		{
			all += Share(i);
		}
		foreach (Item i in items)
		{
			(i.X, i.Y, i.W, i.H) = (x, y, (w - Gap * (items.Length - 1)) * Share(i) / all, h);
			x += i.W + Gap;
			p.Items.Add(i);
		}
		return y + h + Gap;
	}

	private static double Header(Panel p, double x, double y, double w, string text)
	{
		p.Items.Add(new Item { Kind = Kind.Header, X = x, Y = y + 3.0, W = w, H = 16.0, Text = text });
		return y + 21.0;
	}

	private static void Label(Panel p, double x, double y, double w, double h, string text, int align = 0)
	{
		p.Items.Add(new Item { Kind = Kind.Label, X = x, Y = y, W = w, H = h, Text = text, Align = align });
	}

	private void LayOut()
	{
		double s = S, w = PixelW / s, h = PixelH / s;
		foreach (Panel p in Panels)
		{
			p.Items.Clear();
		}
		(top.X, top.Y, top.W, top.H) = (0, 0, w, TopH);
		(left.X, left.Y, left.W, left.H) = (0, TopH, LeftW, h - TopH - HintH);
		(right.X, right.Y, right.W, right.H) = (w - EditW, TopH, EditW, h - TopH - HintH);
		(hints.X, hints.Y, hints.W, hints.H) = (0, h - HintH, w, HintH);
		LayOutTop(w);
		LayOutPalette(LayOutTools());
		LayOutEdit();
		LayOutOptions(w, h);
	}

	private void LayOutTop(double w)
	{
		EditBounds b = voxels.Bounds;
		string size = b.IsEmpty ? Lang.L("empty", "пусто")
			: string.Format(Lang.L("{0} × {1} × {2} voxels, {3:N0} in all", "{0} × {1} × {2}, вокселей: {3:N0}"), b.SizeX, b.SizeY, b.SizeZ, voxels.Count);
		if (voxels.Selection != null)
		{
			size += string.Format(Lang.L("   ·   selected: {0:N0}", "   ·   выделено: {0:N0}"), voxels.Selection.Count);
		}
		string title = (name != null ? ModelFiles.LeafOf(name) : job.NewName) + (Unsaved ? " *" : "");
		Label(top, 10.0, 0.0, w - 560.0, TopH, title + "   ·   " + size);
		double x = w - 6.0;
		void Right(double width, Item i)
		{
			x -= width;
			(i.X, i.Y, i.W, i.H) = (x, 5.0, width, TopH - 10.0);
			top.Items.Add(i);
			x -= 4.0;
		}
		Right(92.0, Button(Lang.L("Close", "Закрыть"), Lang.L("Back to the browser [Esc]", "Вернуться в браузер [Esc]"), AskClose, enabled: !busy));
		Right(150.0, Button(Lang.L("Save as new", "Сохранить как новую"), Lang.L("Save under another name, the original stays as it was [Ctrl+Shift+S]", "Сохранить под другим именем, исходная модель не изменится [Ctrl+Shift+S]"), SaveAsNew, enabled: !busy));
		if (name != null)
		{
			Right(100.0, Button(Lang.L("Save", "Сохранить"), Lang.L("Save into the same model [Ctrl+S]. Its previous version is kept in autochisel\\editor_backup", "Сохранить в ту же модель [Ctrl+S]. Прежняя версия остаётся в autochisel\\editor_backup"), Save, enabled: !busy && Unsaved));
		}
		x -= 8.0;
		Right(30.0, Button("", Lang.L("Redo [Ctrl+Y]", "Вернуть [Ctrl+Y]"), Redo, enabled: !busy && voxels.CanRedo, icon: IconRedo));
		Right(30.0, Button("", Lang.L("Undo [Ctrl+Z]", "Отменить [Ctrl+Z]"), Undo, enabled: !busy && voxels.CanUndo, icon: IconUndo));
	}

	/// <summary>Width of what is in the left panel.</summary>
	private const double LeftRoom = 204.0;

	/// <summary>Places in a row of the palette: more of them, and smaller, on a low screen.</summary>
	private int Columns = 12;

	/// <summary>A place of the palette: whole pixels on the screen, so all squares are alike.</summary>
	private double Cell => Math.Floor(LeftRoom / Columns * S) / S;

	/// <summary>The palette and the chosen colour, from <paramref name="y"/> down.</summary>
	private void LayOutPalette(double y)
	{
		// Heading, chosen colour, a field to mix it in and the hue have to fit below the squares.
		const double Rest = 21.0 + 6.0 + 40.0 + 60.0 + 4.0 + 14.0 + 6.0;
		for (Columns = 12; Columns < 18 && y + Math.Ceiling(255.0 / Columns) * Cell + Rest > left.H; Columns++)
		{
		}
		double x = 7.0, w = Columns * Cell;
		y = Header(left, x, y, w, Lang.L("Palette", "Палитра"));
		double at = x + w;
		void Order(int kind, string text, double width, string hint)
		{
			Item i = Button(text, hint, () => SetPaletteOrder(kind), ModSettings.Instance.EditorPaletteOrder == kind);
			at -= width;
			(i.X, i.Y, i.W, i.H) = (at, y - 20.0, width, 17.0);
			left.Items.Add(i);
			at -= Gap;
		}
		Order(2, Lang.L("light", "яркость"), 54.0, Lang.L("Sort: from dark to light", "Сортировать: от тёмных к светлым"));
		Order(1, Lang.L("hue", "оттенок"), 54.0, Lang.L("Sort: greys first, then around the colour wheel", "Сортировать: сначала серые, затем по цветовому кругу"));
		Order(0, "№", 24.0, Lang.L("Unsorted: the model's own order", "Без сортировки: порядок самой модели"));
		double rows = Math.Ceiling(255.0 / Columns);
		left.Items.Add(new Item { Kind = Kind.Palette, X = x, Y = y, W = w, H = rows * Cell,
			Hint = Lang.L("Click: take the colour. Empty place: a new colour. Small square: the model does not use this colour", "Клик — взять цвет. Пустое место — новый цвет. Маленький квадратик — цвета нет ни на одном вокселе") });
		y += rows * Cell + 6.0;
		byte[] c = voxels.Palette[colour];
		string block = job.Mapping != null && job.Mapping.TryGet(colour, out Vintagestory.API.Common.AssetLocation loc) ? BlockName(loc) : "";
		Label(left, x + 42.0, y, w - 42.0, 18.0, string.Format("#{0:X2}{1:X2}{2:X2}  ·  {3}", c[0], c[1], c[2], colour));
		Label(left, x + 42.0, y + 16.0, w - 42.0, 18.0, block.Length > 0 ? block : Lang.L("no block yet", "блок не назначен"));
		left.Items.Add(new Item { Kind = Kind.Label, X = x, Y = y, W = 36.0, H = 34.0, Tag = 1 });
		y += 40.0;
		double room = left.H - y - 6.0 - 20.0;
		double shade = Math.Clamp(room, 40.0, 130.0);
		left.Items.Add(new Item { Kind = Kind.Shade, X = x, Y = y, W = w, H = shade,
			Hint = Lang.L("Changes this colour everywhere in the model", "Меняет этот цвет сразу во всей модели") });
		y += shade + 4.0;
		left.Items.Add(new Item { Kind = Kind.Hue, X = x, Y = y, W = w, H = 14.0, Hint = Lang.L("Hue", "Оттенок") });
	}

	/// <summary>The colour shown at each place of the palette. Only the order of showing: colours keep their numbers, which their blocks go by.</summary>
	private byte[] order;

	private void SetPaletteOrder(int kind)
	{
		ModSettings.Instance.EditorPaletteOrder = kind;
		ModSettings.Instance.Save(capi);
		SortPalette();
	}

	/// <summary>
	/// Sorts when the editor opens and when it is asked for, not after every change: a colour being mixed would run away
	/// from under the mouse. The model's colours come first, then those it does not use, then the empty places.
	/// </summary>
	private void SortPalette()
	{
		int kind = ModSettings.Instance.EditorPaletteOrder;
		double[] key = new double[256];
		int[] group = new int[256];
		for (int i = 1; i < 255; i++)
		{
			byte[] c = voxels.Palette[i];
			group[i] = used[i] ? 0 : c[3] != 0 ? 1 : 2;
			if (group[i] == 2)
			{
				continue;
			}
			var (light, a, b) = BlockColorPicker.Lab(c[0], c[1], c[2]);
			key[i] = light;
			if (kind == 1 && a * a + b * b >= 64.0)
			{
				// Twelve steps around the wheel, from dark to light in each; greys lie before the first one.
				double turn = (Math.Atan2(b, a) / (Math.PI * 2.0) + 1.0) % 1.0;
				key[i] += 1000.0 * (1 + (int)(turn * 12.0));
			}
		}
		byte[] sorted = new byte[255];
		for (int i = 0; i < 255; i++)
		{
			sorted[i] = (byte)(i + 1);
		}
		if (kind != 0)
		{
			Array.Sort(sorted, 0, 254, Comparer<byte>.Create((p, q) => group[p] != group[q] ? group[p].CompareTo(group[q])
				: key[p] != key[q] ? key[p].CompareTo(key[q]) : p.CompareTo(q)));
		}
		order = sorted;
		uiDirty = true;
	}

	private readonly Dictionary<string, string> blockNames = new Dictionary<string, string>();

	private string BlockName(Vintagestory.API.Common.AssetLocation loc)
	{
		string code = loc.ToString();
		if (!blockNames.TryGetValue(code, out string n))
		{
			Vintagestory.API.Common.Block b = capi.World.GetBlock(loc);
			blockNames[code] = n = b != null ? b.GetPlacedBlockName(capi.World, null) ?? code : code;
		}
		return n;
	}

	/// <summary>Everything that says what the mouse does, in rows; returns where the palette can start.</summary>
	private double LayOutTools()
	{
		Panel p = left;
		const double x = 7.0, w = LeftRoom, High = 30.0;
		double y = 4.0;
		Item ShapeButton(Shape s, string hint, Action<Context, double, double, double> icon) => Button("", hint, () => SetShape(s), Builds && shape == s, !busy, icon);
		Item ToolButton(Tool t, string text, string hint, Action<Context, double, double, double> icon = null) => Button(text, hint, () => SetTool(t), tool == t, !busy, icon);
		y = Header(p, x, y, w, Lang.L("Brush", "Кисть"));
		y = Line(p, x, y, w, High,
			ShapeButton(Shape.Voxel, Lang.L("Voxels [V]: size with - and +", "Воксели [V]: размер клавишами - и +"), IconVoxel),
			ShapeButton(Shape.Face, Lang.L("Side [F]: drag to pull the whole side out or push it in", "Грань [F]: потяните, чтобы вытянуть или вдавить всю грань"), IconFace),
			ShapeButton(Shape.Box, Lang.L("Shape [B]: drag its base, the wheel makes it higher, Shift: equal sides", "Фигура [B]: тяните основание, колесо меняет высоту, Shift — равные стороны"), IconBox),
			ShapeButton(Shape.Line, Lang.L("Line [L]: from here to there", "Линия [L]: от точки до точки"), IconLine),
			ShapeButton(Shape.Stamp, Lang.L("Stamp [P]: puts the copied part where you click", "Штамп [P]: ставит скопированную часть, куда кликнете"), IconStamp),
			ToolButton(Tool.Pick, "", Lang.L("Pick a colour from the model [Alt + click]", "Взять цвет с модели [Alt + клик]"), IconPick));
		y = Header(p, x, y, w, Lang.L("Action", "Действие"));
		y = Line(p, x, y, w, 26.0,
			ToolButton(Tool.Attach, Lang.L("Attach", "Добавить"), Lang.L("Build voxels [T]", "Ставить воксели [T]")),
			ToolButton(Tool.Erase, Lang.L("Erase", "Стереть"), Lang.L("Remove voxels [R]", "Убирать воксели [R]")),
			ToolButton(Tool.Paint, Lang.L("Paint", "Красить"), Lang.L("Paint voxels [G]", "Красить воксели [G]")));
		y = Header(p, x, y, w, Lang.L("Selection", "Выделение"));
		y = Line(p, x, y, w, High,
			ToolButton(Tool.Marquee, "", Lang.L("Frame [M]: everything inside it. Shift adds, Ctrl removes", "Рамка [M]: всё, что в неё попало. Shift — добавить, Ctrl — убрать"), IconMarquee),
			ToolButton(Tool.Wand, "", Lang.L("Wand [N]: connected voxels. Shift adds, Ctrl removes", "Палочка [N]: связанные воксели. Shift — добавить, Ctrl — убрать"), IconWand),
			ToolButton(Tool.Move, Lang.L("Move", "Двигать"), Lang.L("Move the selection [C], Shift: towards you. Arrows and PageUp/PageDown: by one voxel", "Двигать выделенное [C], с Shift — к себе и от себя. Стрелки и PageUp/PageDown — на воксель")));
		// Mirror and through side by side.
		const double between = 10.0, half = (w - between) / 2.0;
		Item Axis(int a, string hint, bool on, Action<int> click) => Button("XYZ".Substring(a, 1), hint, () => click(a), on, !busy);
		string[] mirror = { Lang.L("Draw on both sides at once: left and right [1]", "Рисовать сразу с двух сторон: слева и справа [1]"), Lang.L("Draw on both sides at once: above and below [2]", "Рисовать сразу с двух сторон: сверху и снизу [2]"), Lang.L("Draw on both sides at once: front and back [3]", "Рисовать сразу с двух сторон: спереди и сзади [3]") };
		string through = Lang.L("The brush goes through the whole model along this axis [Ctrl+1, 2, 3]", "Кисть проходит через всю модель вдоль этой оси [Ctrl+1, 2, 3]");
		Header(p, x + half + between, y, half, Lang.L("Through", "Насквозь"));
		y = Header(p, x, y, half, Lang.L("Mirror", "Зеркало"));
		Line(p, x + half + between, y, half, Row, Axis(0, through, brush.Through[0], ToggleThrough), Axis(1, through, brush.Through[1], ToggleThrough), Axis(2, through, brush.Through[2], ToggleThrough));
		return Line(p, x, y, half, Row, Axis(0, mirror[0], brush.Mirror[0], ToggleMirror), Axis(1, mirror[1], brush.Mirror[1], ToggleMirror), Axis(2, mirror[2], brush.Mirror[2], ToggleMirror)) + 2.0;
	}

	private void LayOutEdit()
	{
		Panel p = right;
		double x = 6.0, y = 4.0, w = EditW - 12.0;
		bool can = !busy;
		Item B(string text, string hint, Action click, bool on = false) => Button(text, hint, click, on, can);
		string part = Lang.L(" (the selection, or the whole model)", " (выделенное, а без выделения — всю модель)");
		y = Header(p, x, y, w, Lang.L("Select", "Выделить"));
		y = Line(p, x, y, w, Row, B(Lang.L("All", "Всё"), Lang.L("Select everything [Ctrl+A]", "Выделить всё [Ctrl+A]"), SelectAll),
			B(Lang.L("None", "Снять"), Lang.L("Drop the selection [Ctrl+D]", "Снять выделение [Ctrl+D]"), SelectNone),
			B(Lang.L("Invert", "Инверсия"), Lang.L("Select what is not selected [Ctrl+I]", "Выделить то, что не выделено [Ctrl+I]"), SelectInverse),
			B(Lang.L("Colour", "Цвет"), Lang.L("Select all voxels of the chosen colour. Shift adds, Ctrl removes", "Выделить все воксели выбранного цвета. Shift — добавить, Ctrl — убрать"), SelectColour));
		y = Header(p, x, y, w, Lang.L("Edit", "Правка"));
		y = Line(p, x, y, w, Row, B(Lang.L("Copy", "Копия"), Lang.L("Copy [Ctrl+C]", "Копировать [Ctrl+C]") + part, Copy),
			B(Lang.L("Cut", "Вырезать"), Lang.L("Cut the selection out [Ctrl+X]", "Вырезать выделенное [Ctrl+X]"), Cut),
			B(Lang.L("Paste", "Вставить"), Lang.L("Paste where it was copied, selected and ready to be moved [Ctrl+V]", "Вставить на прежнее место, выделенным и готовым к переносу [Ctrl+V]"), Paste));
		y = Line(p, x, y, w, Row, B(Lang.L("Fill with colour", "Залить цветом"), Lang.L("Paint with the chosen colour [I]", "Перекрасить в выбранный цвет [I]") + part, FillColour),
			B(Lang.L("Delete", "Удалить"), Lang.L("Delete the selection [Delete]", "Удалить выделенное [Delete]"), DeleteSelected));
		double lab = 78.0;
		void Axes(string text, string hint, Action<int> click)
		{
			Label(p, x, y, lab, Row, text);
			y = Line(p, x + lab, y, w - lab, Row, B("X", hint, () => click(0)), B("Y", hint, () => click(1)), B("Z", hint, () => click(2)));
		}
		Axes(Lang.L("Turn 90°", "Повернуть"), Lang.L("Turn a quarter around this axis", "Повернуть на 90° вокруг этой оси") + part, TurnModel);
		Axes(Lang.L("Flip", "Отразить"), Lang.L("Mirror along this axis", "Отразить вдоль этой оси") + part, FlipModel);
		Axes(Lang.L("Repeat", "Повторить"), Lang.L("Put a copy right beside it along this axis; click again for one more", "Поставить копию вплотную вдоль этой оси; ещё клик — ещё одна"), a => Repeat(a, false));
		Axes(Lang.L("Other half", "Половина"), Lang.L("Put a mirrored copy right beside it: makes a whole of a half", "Приставить зеркальную копию: из половины получится целое"), a => Repeat(a, true));
		Label(p, x, y, lab, Row, Lang.L("Size", "Размер"));
		y = Line(p, x + lab, y, w - lab, Row, B("× 2", Lang.L("Twice as large", "Вдвое больше") + part, () => ScaleModel(true)), B("÷ 2", Lang.L("Half as large: details of one voxel get lost", "Вдвое меньше: детали в один воксель пропадут") + part, () => ScaleModel(false)));
		y = Header(p, x, y, w, Lang.L("Body", "Объём"));
		y = Line(p, x, y, w, Row, B(Lang.L("Hollow out", "Полый"), Lang.L("Remove the voxels nobody sees inside", "Убрать изнутри воксели, которых не видно"), () => Reshape(EditTools.Reshape.Hull)),
			B(Lang.L("Fill inside", "Заполнить"), Lang.L("Fill closed hollows with the chosen colour", "Залить замкнутые пустоты выбранным цветом"), FillInside));
		y = Line(p, x, y, w, Row, B(Lang.L("Grow", "Нарастить"), Lang.L("One more layer all around", "Добавить слой со всех сторон") + part, () => Reshape(EditTools.Reshape.Grow)),
			B(Lang.L("Shrink", "Сточить"), Lang.L("Take the outer layer off", "Снять слой со всех сторон") + part, () => Reshape(EditTools.Reshape.Shrink)));
		y = Header(p, x, y, w, Lang.L("Slice", "Срез"));
		p.Items.Add(Button(Lang.L("reset", "сбросить"), Lang.L("Show the whole model", "Показать модель целиком"), ResetSlice, enabled: can));
		Item reset = p.Items[^1];
		(reset.X, reset.Y, reset.W, reset.H) = (x + w - 66.0, y - 20.0, 66.0, 17.0);
		for (int a = 0; a < 3; a++)
		{
			p.Items.Add(new Item { Kind = Kind.Range, X = x, Y = y, W = w, H = 19.0, Tag = a, Enabled = can,
				Hint = Lang.L("Hides layers from either end. Tools do not touch what is hidden", "Прячет слои с любого конца. Спрятанное инструменты не трогают") });
			y += 20.0;
		}
		y = Header(p, x, y, w, Lang.L("View", "Вид"));
		y = Line(p, x, y, w, Row, B(Lang.L("Edges", "Рёбра"), Lang.L("Lines between voxels [Ctrl+E]", "Линии между вокселями [Ctrl+E]"), () => Toggle(ref view.Edges), view.Edges),
			B(Lang.L("Blocks", "Блоки"), Lang.L("Borders of whole blocks, 16 voxels each [Ctrl+G]", "Границы целых блоков, по 16 вокселей [Ctrl+G]"), () => Toggle(ref view.Blocks), view.Blocks),
			B(Lang.L("Shade", "Тени"), Lang.L("Shadows in corners", "Тени в углах"), () => Toggle(ref view.Shadows), view.Shadows),
			B(Lang.L("Floor", "Пол"), Lang.L("The floor and the frame around the model", "Пол и рамка вокруг модели"), delegate
			{
				Toggle(ref view.Floor);
				showFrame = view.Floor;
				overlayFor = 0;
			}, view.Floor));
		Item look = B(Lang.L("Perspective", "Перспектива"), Lang.L("With perspective, or like a drawing", "С перспективой или как на чертеже"), () => Toggle(ref view.Perspective), view.Perspective);
		if (job.Mapping != null && !job.Mapping.IsEmpty)
		{
			y = Line(p, x, y, w, Row, look, B(Lang.L("Block colours", "Цвета блоков"), Lang.L("Show the colours of the assigned blocks", "Показать цвета назначенных блоков"), ToggleBlockColours, view.PaletteOverride != null));
		}
		else
		{
			y = Line(p, x, y, w, Row, look);
		}
		void From(double yaw, double pitch)
		{
			view.Rotate(yaw, pitch);
			view.Frame(view.VisibleBounds);
		}
		Line(p, x, y, w, Row, B(Lang.L("Front", "Перёд"), Lang.L("From the front", "Спереди"), () => From(Math.PI, 0.0)),
			B(Lang.L("Side", "Бок"), Lang.L("From the side; again: from the other one", "Сбоку; ещё раз — с другого бока"), () => From(Math.Abs(view.Yaw + Math.PI / 2.0) < 1e-6 && view.Pitch == 0.0 ? Math.PI / 2.0 : -Math.PI / 2.0, 0.0)),
			B(Lang.L("Top", "Верх"), Lang.L("From above", "Сверху"), () => From(Math.PI, -Math.PI / 2.0)),
			B(Lang.L("All", "Всё"), Lang.L("The whole model in the picture [5]", "Вся модель в кадре [5]"), () => view.Frame(view.VisibleBounds)));
	}

	private void ToggleBlockColours()
	{
		if (view.PaletteOverride != null)
		{
			view.PaletteOverride = null;
			return;
		}
		List<byte> all = new List<byte>(job.Mapping.Assignments.Keys);
		view.PaletteOverride = BlockColorPicker.BuildPaletteOverride(capi, job.Mapping, all);
	}

	/// <summary>The options of the present tool, in the middle under the picture.</summary>
	private void LayOutOptions(double w, double h)
	{
		Panel p = options;
		double x = 6.0;
		const double y = 5.0, bh = 24.0;
		void Text(string t, double width)
		{
			Label(p, x, y, width, bh, t);
			x += width + 2.0;
		}
		void Put(string t, double width, string hint, bool on, Action click, bool enabled = true)
		{
			Item i = Button(t, hint, click, on, enabled && !busy);
			(i.X, i.Y, i.W, i.H) = (x, y, width, bh);
			p.Items.Add(i);
			x += width + 2.0;
		}
		void Space() => x += 10.0;
		void Sizes()
		{
			Text(Lang.L("Size", "Размер"), 48.0);
			Put("-", 24.0, Lang.L("Smaller [-], also Ctrl+Alt+wheel", "Меньше [-], также Ctrl+Alt+колесо"), false, () => Resize(-1));
			Label(p, x, y, 34.0, bh, size.ToString(), 1);
			x += 36.0;
			Put("+", 24.0, Lang.L("Larger [+], also Ctrl+Alt+wheel", "Больше [+], также Ctrl+Alt+колесо"), false, () => Resize(1));
			Space();
			Put(Lang.L("Cube", "Куб"), 52.0, Lang.L("Square brush", "Квадратная кисть"), !round, () => round = false);
			Put(Lang.L("Ball", "Шар"), 52.0, Lang.L("Round brush", "Круглая кисть"), round, () => round = true);
			Space();
			Put(Lang.L("Flat", "Плоская"), 70.0, Lang.L("One voxel thick", "Толщиной в один воксель"), flat, () => flat = !flat);
		}
		void Connected()
		{
			Put(Lang.L("Same colour", "Тот же цвет"), 94.0, Lang.L("Only voxels of the clicked colour", "Только воксели того же цвета"), !anyColour, () => anyColour = false);
			Put(Lang.L("Any colour", "Любой цвет"), 94.0, Lang.L("Voxels of any colour", "Воксели любого цвета"), anyColour, () => anyColour = true);
			Space();
			Put(Lang.L("Across corners", "Через углы"), 100.0, Lang.L("Also what touches only at a corner", "Брать и то, что касается только углом"), corners, () => corners = !corners);
		}
		if (tool == Tool.Marquee)
		{
			Text(Lang.L("Drag a frame. Shift: add, Ctrl: remove, click: drop", "Обведите рамкой. Shift — добавить, Ctrl — убрать, клик — снять"), 440.0);
		}
		else if (tool == Tool.Wand)
		{
			Put(Lang.L("Connected", "Связанные"), 84.0, Lang.L("Only voxels connected with the clicked one", "Только связанные с выбранным"), !wholeColour, () => wholeColour = false);
			Put(Lang.L("Everywhere", "Везде"), 84.0, Lang.L("Every voxel of this colour in the model", "Все воксели этого цвета в модели"), wholeColour, () => wholeColour = true);
			if (!wholeColour)
			{
				Space();
				Connected();
			}
		}
		else if (tool == Tool.Move)
		{
			Text(Lang.L("Drag the selection. Shift: towards you or away", "Тяните выделенное. С Shift — к себе и от себя"), 340.0);
		}
		else if (tool == Tool.Pick)
		{
			Text(Lang.L("Click a voxel to take its colour", "Кликните по вокселю, чтобы взять его цвет"), 300.0);
		}
		else if (shape is Shape.Voxel or Shape.Line)
		{
			Sizes();
		}
		else if (shape == Shape.Face)
		{
			Connected();
		}
		else if (shape == Shape.Box)
		{
			void Kinds(Solid k, string t, double width) => Put(t, width, t, solid == k, () => solid = k);
			Kinds(Solid.Box, Lang.L("Box", "Брусок"), 62.0);
			Kinds(Solid.Cylinder, Lang.L("Cylinder", "Цилиндр"), 72.0);
			Kinds(Solid.Ellipsoid, Lang.L("Ball", "Шар"), 50.0);
			Kinds(Solid.Pyramid, Lang.L("Pyramid", "Пирамида"), 80.0);
			Kinds(Solid.Cone, Lang.L("Cone", "Конус"), 58.0);
			Space();
			bool walls = solid is not (Solid.Pyramid or Solid.Cone);
			Put(Lang.L("Hollow", "Полая"), 62.0, Lang.L("Only walls one voxel thick", "Только стенки в один воксель"), hollow && walls, () => hollow = !hollow, walls);
		}
		else if (clipboard == null)
		{
			Text(Lang.L("Select a part and press Ctrl+C, then put it anywhere", "Выделите часть, нажмите Ctrl+C и ставьте её куда угодно"), 400.0);
		}
		else
		{
			Text(string.Format("{0} × {1} × {2}", clipboard.SizeX, clipboard.SizeY, clipboard.SizeZ), 100.0);
			Text(Lang.L("Turn", "Повернуть"), 66.0);
			for (int a = 0; a < 3; a++)
			{
				int about = a;
				Put("XYZ".Substring(a, 1), 26.0, Lang.L("Turn the stamp a quarter around this axis", "Повернуть штамп на 90° вокруг этой оси"), false, () => TurnClipboard(about));
			}
		}
		double wide = x + 4.0, mid = LeftW + (w - LeftW - EditW) / 2.0;
		(p.X, p.Y, p.W, p.H) = (Math.Max(LeftW + 4.0, mid - wide / 2.0), h - HintH - 34.0 - 8.0, wide, 34.0);
	}

	// ------------------------------------------------------------------ drawing

	private int StateKey()
	{
		return HashCode.Combine(HashCode.Combine(PixelW, PixelH, S), HashCode.Combine(voxels.Version, busy, name, colour, view.PaletteOverride != null), HashCode.Combine(tool, shape, size));
	}

	private void RenderPanels()
	{
		int state = StateKey();
		if (uiDirty || state != laidOutFor)
		{
			uiDirty = false;
			laidOutFor = state;
			LayOut();
			hintDirty = true;
		}
		if (told != null && capi.ElapsedMilliseconds - toldAt > 6000)
		{
			told = null;
			hintDirty = true;
		}
		double s = S, mx = capi.Input.MouseX / s, my = capi.Input.MouseY / s;
		Item over = drag is Drag.None && !PopupOpen ? At(mx, my, out _) : drag == Drag.Panel ? pressed : null;
		if (over != hoverItem)
		{
			hoverItem = over;
			hintDirty = true;
		}
		hints.Items.Clear();
		string text = failed != null ? Lang.L("The graphics card cannot show the editor: ", "Видеокарта не может показать редактор: ") + failed
			: busy ? busyText + Dots() : hoverItem != null && hoverItem.Hint.Length > 0 ? hoverItem.Hint : told ?? DefaultHint();
		double w = PixelW / s;
		Label(hints, 10.0, 0.0, w - 330.0, HintH, text);
		string at = DragText();
		if (at.Length == 0 && hover.Ok && !busy)
		{
			var (hx, hy, hz) = (hover.X - voxels.Bounds.MinX + 1, hover.Y - floor + 1, hover.Z - voxels.Bounds.MinZ + 1);
			at = voxels.Bounds.IsEmpty || hover.OnFloor ? "" : $"X {hx}   Y {hy}   Z {hz}";
		}
		if (view.Waiting > 64 && !busy)
		{
			at = string.Format(Lang.L("drawing: {0:N0} parts left   ", "дорисовываю, осталось частей: {0:N0}   "), view.Waiting) + at;
		}
		Label(hints, w - 320.0, 0.0, 310.0, HintH, at, 2);
		foreach (Panel p in Panels)
		{
			if (p.W > 0 && p.H > 0)
			{
				RenderPanel(p, s);
			}
		}
		RenderMarquee();
	}

	private string Dots()
	{
		return new string('.', (int)(capi.ElapsedMilliseconds / 400 % 4));
	}

	private string DefaultHint()
	{
		return Lang.L("Right button: turn · middle or Space: move · wheel: zoom · W A S D Q E: fly · Alt: pick a colour · Ctrl+Z: undo",
			"Правая кнопка — вращать · средняя или пробел — сдвигать · колесо — приближать · W A S D Q E — лететь · Alt — взять цвет · Ctrl+Z — отменить");
	}

	/// <summary>Size of what is being drawn.</summary>
	private string DragText()
	{
		if (drag != Drag.Tool || !from.Ok || !voxels.InStep)
		{
			return "";
		}
		if (tool == Tool.Move)
		{
			return $"X {movedX:+0;-0;0}   Y {movedY:+0;-0;0}   Z {movedZ:+0;-0;0}";
		}
		if (shape == Shape.Box)
		{
			Corners(from, last, depth, out int x0, out int y0, out int z0, out int x1, out int y1, out int z1);
			return $"{x1 - x0 + 1} × {y1 - y0 + 1} × {z1 - z0 + 1}";
		}
		return shape == Shape.Face && face != null ? string.Format(Lang.L("{0:N0} voxels × {1}", "вокселей {0:N0} × {1}"), face.Count, depth) : "";
	}

	private void RenderPanel(Panel p, double s)
	{
		// From edge to edge: widths rounded on their own leave gaps the windows below show through.
		int px = (int)Math.Round(p.X * s), py = (int)Math.Round(p.Y * s);
		int tw = Math.Max(1, (int)Math.Round((p.X + p.W) * s) - px), th = Math.Max(1, (int)Math.Round((p.Y + p.H) * s) - py);
		HashCode hash = new HashCode();
		hash.Add(tw);
		hash.Add(th);
		foreach (Item i in p.Items)
		{
			hash.Add(HashCode.Combine(i.Kind, i.X, i.Y, i.W, i.H, i.Text, i.On, i.Enabled));
			hash.Add(i == hoverItem && i.Click != null);
			switch (i.Kind)
			{
			case Kind.Palette:
				hash.Add(order);
				hash.Add(voxels.Palette);
				hash.Add(colour);
				foreach (bool u in used)
				{
					hash.Add(u);
				}
				break;
			case Kind.Shade:
			case Kind.Hue:
				hash.Add(voxels.Palette);
				hash.Add(colour);
				hash.Add(hueKept);
				break;
			case Kind.Range:
				hash.Add(cutLo[i.Tag]);
				hash.Add(cutHi[i.Tag]);
				hash.Add(voxels.Bounds);
				hash.Add(i == hoverItem);
				break;
			case Kind.Label when i.Tag == 1:
				hash.Add(voxels.Palette);
				hash.Add(colour);
				break;
			}
		}
		int key = hash.ToHashCode();
		if (p.Tex == null || p.Tex.Disposed || p.Drawn != key)
		{
			p.Drawn = key;
			using ImageSurface surface = new ImageSurface(Format.Argb32, tw, th);
			using (Context ctx = new Context(surface))
			{
				Paint(ctx, p, s, tw, th);
			}
			p.Tex ??= new LoadedTexture(capi);
			capi.Gui.LoadOrUpdateCairoTexture(surface, linearMag: false, ref p.Tex);
		}
		capi.Render.Render2DTexturePremultipliedAlpha(p.Tex.TextureId, px, py, tw, th, 55f);
	}

	private static readonly double[] Gold = { 0.98, 0.8, 0.4 };

	private void Paint(Context ctx, Panel p, double s, int tw, int th)
	{
		if (p == options)
		{
			ctx.SetSourceRGBA(0.10, 0.096, 0.09, 0.93);
			GuiElement.RoundRectangle(ctx, 0.0, 0.0, tw, th, 4.0 * s);
			ctx.Fill();
		}
		else
		{
			double k = p == top || p == hints ? 0.085 : 0.115;
			ctx.SetSourceRGBA(k, k * 0.96, k * 0.91, 1.0);
			ctx.Paint();
		}
		ctx.SelectFontFace(GuiStyle.StandardFontName, FontSlant.Normal, FontWeight.Normal);
		double[] ink = GuiStyle.DialogDefaultTextColor;
		foreach (Item i in p.Items)
		{
			double x = Math.Round(i.X * s), y = Math.Round(i.Y * s), w = Math.Round((i.X + i.W) * s) - x, h = Math.Round((i.Y + i.H) * s) - y;
			switch (i.Kind)
			{
			case Kind.Header:
				ctx.SetSourceRGBA(ink[0], ink[1], ink[2], 0.55);
				Write(ctx, i.Text, x + 1.0, y, w, h, 11.5 * s, 0);
				break;
			case Kind.Label when i.Tag == 1:
				byte[] c = voxels.Palette[colour];
				ctx.SetSourceRGB(c[0] / 255.0, c[1] / 255.0, c[2] / 255.0);
				GuiElement.RoundRectangle(ctx, x, y, w, h, 3.0 * s);
				ctx.Fill();
				break;
			case Kind.Label:
				ctx.SetSourceRGBA(ink[0], ink[1], ink[2], 0.95);
				Write(ctx, i.Text, x, y, w, h, 13.0 * s, i.Align);
				break;
			case Kind.Button:
				bool lit = i == hoverItem && i.Enabled;
				if (i.On)
				{
					ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], lit ? 0.34 : 0.24);
				}
				else
				{
					ctx.SetSourceRGBA(1.0, 1.0, 1.0, !i.Enabled ? 0.03 : lit ? 0.15 : 0.075);
				}
				GuiElement.RoundRectangle(ctx, x, y, w, h, 2.5 * s);
				ctx.Fill();
				if (i.On || lit)
				{
					ctx.SetSourceRGBA(Gold[0], Gold[1], Gold[2], i.Enabled ? 1.0 : 0.4);
				}
				else
				{
					ctx.SetSourceRGBA(ink[0], ink[1], ink[2], i.Enabled ? 0.95 : 0.3);
				}
				if (i.Icon != null)
				{
					double side = Math.Min(w, h) * 0.66;
					i.Icon(ctx, x + (w - side) / 2.0, y + (h - side) / 2.0, side);
				}
				else
				{
					Write(ctx, i.Text, x + 3.0 * s, y, w - 6.0 * s, h, 13.0 * s, 1);
				}
				break;
			case Kind.Palette:
				PaintPalette(ctx, x, y, s);
				break;
			case Kind.Shade:
				PaintShade(ctx, x, y, w, h, s);
				break;
			case Kind.Hue:
				using (LinearGradient g = new LinearGradient(x, 0.0, x + w, 0.0))
				{
					for (int k = 0; k <= 6; k++)
					{
						ToRgb(k / 6.0, 1.0, 1.0, out double r, out double gr, out double b);
						g.AddColorStopRgb(k / 6.0, new Color(r, gr, b));
					}
					ctx.SetSource(g);
					ctx.Rectangle(x, y, w, h);
					ctx.Fill();
				}
				Hsv(out double hue, out _, out _);
				Mark(ctx, x + hue * w, y + h / 2.0, 4.0 * s);
				break;
			case Kind.Range:
				PaintRange(ctx, i, x, y, w, h, s);
				break;
			}
		}
	}

	/// <summary>One line of text in the middle of a box's height; made narrower when it does not fit.</summary>
	private static void Write(Context ctx, string text, double x, double y, double w, double h, double size, int align)
	{
		if (string.IsNullOrEmpty(text))
		{
			return;
		}
		ctx.SetFontSize(size);
		double wide = ctx.TextExtents(text).XAdvance;
		if (wide > w)
		{
			size = Math.Max(size * 0.72, size * w / wide);
			ctx.SetFontSize(size);
			wide = ctx.TextExtents(text).XAdvance;
			while (wide > w && text.Length > 2)
			{
				text = text.TrimEnd('…')[..^1].TrimEnd() + "…";
				wide = ctx.TextExtents(text).XAdvance;
			}
		}
		// By the capital letters: the line's own box would put it too high.
		double cap = ctx.TextExtents("H").Height;
		ctx.MoveTo(Math.Round(align == 0 ? x : align == 1 ? x + (w - wide) / 2.0 : x + w - wide), Math.Round(y + (h + cap) / 2.0));
		ctx.ShowText(text);
	}

	private void PaintPalette(Context ctx, double x, double y, double s)
	{
		double pitch = Math.Round(Cell * s);
		// The last place stands for "no colour": only shown where the model has it.
		for (int i = 0; i < (used[255] ? 255 : 254); i++)
		{
			int index = order[i];
			byte[] c = voxels.Palette[index];
			double cx = x + i % Columns * pitch, cy = y + i / Columns * pitch, side = pitch - 1.0;
			bool set = c[3] != 0 || used[index], mine = index == colour;
			if (mine)
			{
				ctx.SetSourceRGB(Gold[0], Gold[1], Gold[2]);
				ctx.Rectangle(cx - 1.0, cy - 1.0, side + 2.0, side + 2.0);
				ctx.Fill();
			}
			double inset = mine ? Math.Round(2.0 * s) : used[index] || !set ? 0.0 : Math.Round(3.0 * s);
			if (set)
			{
				ctx.SetSourceRGB(c[0] / 255.0, c[1] / 255.0, c[2] / 255.0);
			}
			else
			{
				ctx.SetSourceRGBA(0.0, 0.0, 0.0, mine ? 1.0 : 0.22);
			}
			ctx.Rectangle(cx + inset, cy + inset, side - 2.0 * inset, side - 2.0 * inset);
			ctx.Fill();
		}
	}

	private void PaintShade(Context ctx, double x, double y, double w, double h, double s)
	{
		Hsv(out double hue, out double sat, out double val);
		ToRgb(hue, 1.0, 1.0, out double r, out double g, out double b);
		using (LinearGradient across = new LinearGradient(x, 0.0, x + w, 0.0))
		{
			across.AddColorStopRgb(0.0, new Color(1.0, 1.0, 1.0));
			across.AddColorStopRgb(1.0, new Color(r, g, b));
			ctx.SetSource(across);
			ctx.Rectangle(x, y, w, h);
			ctx.Fill();
		}
		using (LinearGradient down = new LinearGradient(0.0, y, 0.0, y + h))
		{
			down.AddColorStop(0.0, new Color(0.0, 0.0, 0.0, 0.0));
			down.AddColorStop(1.0, new Color(0.0, 0.0, 0.0, 1.0));
			ctx.SetSource(down);
			ctx.Rectangle(x, y, w, h);
			ctx.Fill();
		}
		Mark(ctx, x + sat * w, y + (1.0 - val) * h, 4.0 * s);
	}

	private static void Mark(Context ctx, double x, double y, double r)
	{
		ctx.SetSourceRGBA(0.0, 0.0, 0.0, 0.8);
		ctx.Arc(x, y, r + 1.5, 0.0, Math.PI * 2.0);
		ctx.Fill();
		ctx.SetSourceRGB(1.0, 1.0, 1.0);
		ctx.Arc(x, y, r, 0.0, Math.PI * 2.0);
		ctx.Fill();
	}

	private static readonly double[][] AxisInk = { new[] { 0.90, 0.42, 0.38 }, new[] { 0.52, 0.80, 0.42 }, new[] { 0.45, 0.64, 0.95 } };

	// Where the slider's rail begins and ends inside its row.
	private const double RailL = 20.0, RailR = 62.0;

	private void PaintRange(Context ctx, Item i, double x, double y, double w, double h, double s)
	{
		int a = i.Tag;
		EditBounds b = voxels.Bounds;
		int n = b.IsEmpty ? 1 : b.Max(a) - b.Min(a) + 1;
		double[] c = AxisInk[a];
		ctx.SetSourceRGB(c[0], c[1], c[2]);
		Write(ctx, "XYZ".Substring(a, 1), x + 2.0 * s, y, 14.0 * s, h, 13.0 * s, 0);
		double x0 = x + RailL * s, x1 = x + w - RailR * s, mid = y + h / 2.0;
		ctx.SetSourceRGBA(1.0, 1.0, 1.0, 0.12);
		GuiElement.RoundRectangle(ctx, x0, mid - 2.0 * s, x1 - x0, 4.0 * s, 2.0 * s);
		ctx.Fill();
		double lo = x0 + (x1 - x0) * cutLo[a] / n, hi = x0 + (x1 - x0) * (n - cutHi[a]) / n;
		ctx.SetSourceRGBA(c[0], c[1], c[2], 0.9);
		ctx.Rectangle(lo, mid - 2.0 * s, Math.Max(1.0, hi - lo), 4.0 * s);
		ctx.Fill();
		double[] ink = i == hoverItem ? Gold : GuiStyle.DialogDefaultTextColor;
		ctx.SetSourceRGB(ink[0], ink[1], ink[2]);
		foreach (double k in new[] { lo, hi })
		{
			GuiElement.RoundRectangle(ctx, k - 3.0 * s, mid - 7.0 * s, 6.0 * s, 14.0 * s, 2.0 * s);
			ctx.Fill();
		}
		ctx.SetSourceRGBA(ink[0], ink[1], ink[2], 0.9);
		Write(ctx, $"{cutLo[a] + 1}–{n - cutHi[a]}", x + w - (RailR - 7.0) * s, y, (RailR - 7.0) * s, h, 12.0 * s, 2);
	}

	/// <summary>The frame of the selection tool.</summary>
	private void RenderMarquee()
	{
		if (drag != Drag.Tool || tool != Tool.Marquee || !from.Ok)
		{
			return;
		}
		float x0 = (float)Math.Max(viewX, Math.Min(dragX, lastX + viewX)), y0 = (float)Math.Max(viewY, Math.Min(dragY, lastY + viewY));
		float x1 = (float)Math.Min(viewX + viewW, Math.Max(dragX, lastX + viewX)), y1 = (float)Math.Min(viewY + viewH, Math.Max(dragY, lastY + viewY));
		if (x1 - x0 < 2f || y1 - y0 < 2f)
		{
			return;
		}
		// Colours are A B G R here.
		capi.Render.RenderRectangle(x0, y0, 60f, x1 - x0, y1 - y0, unchecked((int)0xFFFFC880));
	}

	// ------------------------------------------------------------------ mouse on the panels

	private Item pressed;

	private Panel pressedIn;

	private Item At(double mx, double my, out Panel on)
	{
		// To the pixel as it is painted.
		double s = S;
		bool Within(double at, double panel, double from, double size)
		{
			double px = Math.Round(at * s) - Math.Round(panel * s);
			return px >= Math.Round(from * s) && px < Math.Round((from + size) * s);
		}
		foreach (Panel p in new[] { options, top, left, right })
		{
			if (mx < p.X || my < p.Y || mx >= p.X + p.W || my >= p.Y + p.H)
			{
				continue;
			}
			on = p;
			foreach (Item i in p.Items)
			{
				if (i.Kind is not (Kind.Header or Kind.Label) && Within(mx, p.X, i.X, i.W) && Within(my, p.Y, i.Y, i.H))
				{
					return i;
				}
			}
			return null;
		}
		on = null;
		return null;
	}

	private bool OverOptions(double x, double y)
	{
		double s = S;
		Panel p = options;
		return x >= p.X * s && y >= p.Y * s && x < (p.X + p.W) * s && y < (p.Y + p.H) * s;
	}

	private bool OptionsMouseDown(double x, double y)
	{
		return OverOptions(x, y) && (PanelMouseDown(x, y) || true);
	}

	private bool PanelMouseDown(double x, double y)
	{
		double s = S;
		pressed = At(x / s, y / s, out pressedIn);
		if (pressed == null || !pressed.Enabled)
		{
			pressed = null;
			return false;
		}
		if (pressed.Kind == Kind.Button)
		{
			Action click = pressed.Click;
			pressed = null;
			click();
			// A switch may have changed the picture or the brush.
			overlayFor = 0;
			view.Touch();
			return true;
		}
		if (pressed.Kind == Kind.Range)
		{
			// The nearer end is taken.
			double at = RangeAt(x);
			EditBounds b = voxels.Bounds;
			if (b.IsEmpty)
			{
				pressed = null;
				return false;
			}
			int n = b.Max(pressed.Tag) - b.Min(pressed.Tag) + 1;
			double lo = cutLo[pressed.Tag], hi = n - cutHi[pressed.Tag];
			rangeHigh = Math.Abs(at - hi) < Math.Abs(at - lo) || (lo == hi && at > hi);
		}
		else if (pressed.Kind is Kind.Shade or Kind.Hue)
		{
			if (busy)
			{
				pressed = null;
				return false;
			}
			DropGhost();
			Hsv(out hueKept, out satKept, out valKept);
			voxels.Begin();
		}
		PanelMouseMove(x, y);
		return true;
	}

	private bool rangeHigh;

	private double RangeAt(double x)
	{
		double s = S;
		int a = pressed.Tag;
		EditBounds b = voxels.Bounds;
		int n = b.IsEmpty ? 1 : b.Max(a) - b.Min(a) + 1;
		double x0 = (pressedIn.X + pressed.X + RailL) * s, x1 = (pressedIn.X + pressed.X + pressed.W - RailR) * s;
		return Math.Clamp((x - x0) / Math.Max(1.0, x1 - x0), 0.0, 1.0) * n;
	}

	private void PanelMouseMove(double x, double y)
	{
		if (pressed == null)
		{
			return;
		}
		double s = S, fx = Math.Clamp((x / s - pressedIn.X - pressed.X) / pressed.W, 0.0, 1.0), fy = Math.Clamp((y / s - pressedIn.Y - pressed.Y) / pressed.H, 0.0, 1.0);
		switch (pressed.Kind)
		{
		case Kind.Palette:
			// In whole pixels from where the squares are painted, or the edge of one would take its neighbour.
			double pitch = Math.Round(Cell * s);
			double px = Math.Floor(x) - Math.Round(pressedIn.X * s) - Math.Round(pressed.X * s), py = Math.Floor(y) - Math.Round(pressedIn.Y * s) - Math.Round(pressed.Y * s);
			int i = Math.Max(0, (int)(py / pitch)) * Columns + Math.Clamp((int)(px / pitch), 0, Columns - 1);
			i = i < 255 ? order[i] : 256;
			// The last place stands for "no colour" of the block itself: only for models that have it.
			if (i < 255 || (i == 255 && used[255]))
			{
				if (i != colour && !busy)
				{
					SetColour((byte)i);
				}
			}
			break;
		case Kind.Shade:
			satKept = fx;
			valKept = 1.0 - fy;
			ApplyColour();
			break;
		case Kind.Hue:
			hueKept = fx;
			ApplyColour();
			break;
		case Kind.Range:
			int a = pressed.Tag, n = voxels.Bounds.Max(a) - voxels.Bounds.Min(a) + 1, at = (int)Math.Round(RangeAt(x));
			if (rangeHigh)
			{
				cutHi[a] = Math.Clamp(n - at, 0, n - 1 - cutLo[a]);
			}
			else
			{
				cutLo[a] = Math.Clamp(at, 0, n - 1 - cutHi[a]);
			}
			ApplySlice();
			break;
		}
		uiDirty = true;
	}

	private void PanelMouseUp()
	{
		if (pressed != null && pressed.Kind is Kind.Shade or Kind.Hue && voxels.InStep)
		{
			voxels.End();
		}
		pressed = null;
	}

	// ------------------------------------------------------------------ colours

	// Hue and saturation of black or grey are not in the colour itself: kept while one is being changed.
	private double hueKept = -1.0, satKept, valKept;

	private void Hsv(out double h, out double s, out double v)
	{
		if (hueKept >= 0.0)
		{
			(h, s, v) = (hueKept, satKept, valKept);
			return;
		}
		byte[] c = voxels.Palette[colour];
		double r = c[0] / 255.0, g = c[1] / 255.0, b = c[2] / 255.0;
		double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
		h = d == 0.0 ? 0.0 : max == r ? ((g - b) / d + 6.0) % 6.0 / 6.0 : max == g ? ((b - r) / d + 2.0) / 6.0 : ((r - g) / d + 4.0) / 6.0;
		s = max == 0.0 ? 0.0 : d / max;
		v = max;
	}

	private static void ToRgb(double h, double s, double v, out double r, out double g, out double b)
	{
		double At(double n)
		{
			double k = (n + h * 6.0) % 6.0;
			return v - v * s * Math.Max(0.0, Math.Min(Math.Min(k, 4.0 - k), 1.0));
		}
		(r, g, b) = (At(5.0), At(3.0), At(1.0));
	}

	private void ApplyColour()
	{
		ToRgb(hueKept, satKept, valKept, out double r, out double g, out double b);
		voxels.SetColour(colour, (byte)Math.Round(r * 255.0), (byte)Math.Round(g * 255.0), (byte)Math.Round(b * 255.0));
	}

	// ------------------------------------------------------------------ icons: solid, in the colour that is set

	private static void Poly(Context ctx, double x, double y, double s, params double[] at)
	{
		ctx.NewPath();
		for (int i = 0; i < at.Length; i += 2)
		{
			ctx.LineTo(x + at[i] * s, y + at[i + 1] * s);
		}
		ctx.ClosePath();
		ctx.Fill();
	}

	/// <summary>A cube of three sides with gaps between them.</summary>
	private static void IconVoxel(Context ctx, double x, double y, double s)
	{
		Poly(ctx, x, y, s, 0.5, 0.0, 0.94, 0.23, 0.5, 0.46, 0.06, 0.23);
		Poly(ctx, x, y, s, 0.02, 0.32, 0.45, 0.55, 0.45, 1.0, 0.02, 0.77);
		Poly(ctx, x, y, s, 0.98, 0.32, 0.55, 0.55, 0.55, 1.0, 0.98, 0.77);
	}

	/// <summary>A flat side with an arrow pulling it up.</summary>
	private static void IconFace(Context ctx, double x, double y, double s)
	{
		Poly(ctx, x, y, s, 0.5, 0.54, 1.0, 0.77, 0.5, 1.0, 0.0, 0.77);
		Poly(ctx, x, y, s, 0.5, 0.0, 0.76, 0.27, 0.6, 0.27, 0.6, 0.48, 0.4, 0.48, 0.4, 0.27, 0.24, 0.27);
	}

	/// <summary>A square and a disc behind each other.</summary>
	private static void IconBox(Context ctx, double x, double y, double s)
	{
		ctx.NewPath();
		ctx.Rectangle(x, y + s * 0.36, s * 0.64, s * 0.64);
		ctx.Fill();
		ctx.Save();
		ctx.NewPath();
		ctx.MoveTo(x, y);
		ctx.LineTo(x + s, y);
		ctx.LineTo(x + s, y + s);
		ctx.LineTo(x + s * 0.72, y + s);
		ctx.LineTo(x + s * 0.72, y + s * 0.28);
		ctx.LineTo(x, y + s * 0.28);
		ctx.ClosePath();
		ctx.Clip();
		ctx.Arc(x + s * 0.66, y + s * 0.34, s * 0.34, 0.0, Math.PI * 2.0);
		ctx.Fill();
		ctx.Restore();
	}

	private static void IconLine(Context ctx, double x, double y, double s)
	{
		Poly(ctx, x, y, s, 0.06, 0.72, 0.72, 0.06, 0.94, 0.28, 0.28, 0.94);
	}

	/// <summary>A rubber stamp.</summary>
	private static void IconStamp(Context ctx, double x, double y, double s)
	{
		ctx.NewPath();
		ctx.Arc(x + s * 0.5, y + s * 0.2, s * 0.2, 0.0, Math.PI * 2.0);
		ctx.Fill();
		Poly(ctx, x, y, s, 0.41, 0.3, 0.59, 0.3, 0.64, 0.52, 0.94, 0.56, 0.94, 0.76, 0.06, 0.76, 0.06, 0.56, 0.36, 0.52);
		ctx.Rectangle(x + s * 0.06, y + s * 0.85, s * 0.88, s * 0.13);
		ctx.Fill();
	}

	/// <summary>A pipette.</summary>
	private static void IconPick(Context ctx, double x, double y, double s)
	{
		ctx.Save();
		ctx.Translate(x + s * 0.5, y + s * 0.5);
		ctx.Rotate(Math.PI / 4.0);
		ctx.NewPath();
		GuiElement.RoundRectangle(ctx, -s * 0.15, -s * 0.66, s * 0.3, s * 0.42, s * 0.14);
		ctx.Fill();
		ctx.Rectangle(-s * 0.26, -s * 0.24, s * 0.52, s * 0.13);
		ctx.Fill();
		ctx.MoveTo(-s * 0.13, -s * 0.05);
		ctx.LineTo(s * 0.13, -s * 0.05);
		ctx.LineTo(s * 0.13, s * 0.4);
		ctx.LineTo(0.0, s * 0.66);
		ctx.LineTo(-s * 0.13, s * 0.4);
		ctx.ClosePath();
		ctx.Fill();
		ctx.Restore();
	}

	/// <summary>Four corners of a frame.</summary>
	private static void IconMarquee(Context ctx, double x, double y, double s)
	{
		double t = s * 0.17, l = s * 0.38;
		ctx.NewPath();
		foreach ((double cx, double cy, double dx, double dy) in new[] { (x, y, 1.0, 1.0), (x + s, y, -1.0, 1.0), (x + s, y + s, -1.0, -1.0), (x, y + s, 1.0, -1.0) })
		{
			ctx.Rectangle(Math.Min(cx, cx + dx * l), Math.Min(cy, cy + dy * t), l, t);
			ctx.Rectangle(Math.Min(cx, cx + dx * t), Math.Min(cy, cy + dy * l), t, l);
		}
		ctx.Fill();
	}

	/// <summary>A wand with a star.</summary>
	private static void IconWand(Context ctx, double x, double y, double s)
	{
		Poly(ctx, x, y, s, 0.0, 0.86, 0.46, 0.4, 0.6, 0.54, 0.14, 1.0);
		double cx = x + s * 0.7, cy = y + s * 0.3;
		ctx.NewPath();
		for (int i = 0; i < 8; i++)
		{
			double r = (i & 1) == 0 ? s * 0.32 : s * 0.11, a = i * Math.PI / 4.0;
			ctx.LineTo(cx + Math.Cos(a) * r, cy + Math.Sin(a) * r);
		}
		ctx.ClosePath();
		ctx.Fill();
	}

	private static void IconUndo(Context ctx, double x, double y, double s)
	{
		ctx.Save();
		ctx.NewPath();
		ctx.LineWidth = s * 0.17;
		ctx.Arc(x + s * 0.54, y + s * 0.62, s * 0.3, -Math.PI * 0.5, Math.PI * 0.6);
		ctx.Stroke();
		ctx.Rectangle(x + s * 0.36, y + s * 0.235, s * 0.19, s * 0.17);
		ctx.Fill();
		ctx.Restore();
		Poly(ctx, x, y, s, 0.4, 0.04, 0.4, 0.6, 0.02, 0.32);
	}

	private static void IconRedo(Context ctx, double x, double y, double s)
	{
		ctx.Save();
		ctx.Translate(2.0 * x + s, 0.0);
		ctx.Scale(-1.0, 1.0);
		IconUndo(ctx, x, y, s);
		ctx.Restore();
	}

	/// <summary>Two arrows from the middle to opposite corners: the preview's button that opens the editor.</summary>
	internal static void DrawExpandIcon(Context ctx, double x, double y, double s)
	{
		Poly(ctx, x, y, s, 0.52, 0.0, 1.0, 0.0, 1.0, 0.48, 0.83, 0.31, 0.63, 0.51, 0.49, 0.37, 0.69, 0.17);
		Poly(ctx, x, y, s, 0.48, 1.0, 0.0, 1.0, 0.0, 0.52, 0.17, 0.69, 0.37, 0.49, 0.51, 0.63, 0.31, 0.83);
	}
}
