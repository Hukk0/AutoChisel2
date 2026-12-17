using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace AutomaticChiselling;

/// <summary>
/// The window of a <see cref="ParameterType.ItemPicker"/> parameter: type part of a block's or item's name
/// (in the game's language) or code, and pick it from the list. The stored value is
/// "block:domain:path" or "item:domain:path", plus "|{attributes}" for a creative inventory stack that has
/// attributes (clutter type...); Enter with nothing found keeps the typed text as it is.
/// </summary>
public class CollectiblePickerPopup : OneTimeDialog
{
    private const int W = 600;

    private const int Rows = 12;

    private const int RowH = 34;

    private const int ListY = 110;

    private sealed class Entry
    {
        public string Name;

        public string Code;

        /// <summary>Lower-case name + code (+ the "type" attribute), what the search looks in.</summary>
        public string Hay;

        public string NameLow;

        /// <summary>Shown in the creative inventory (the "real" things, not every turned variant).</summary>
        public bool Creative;

        /// <summary>The thing as the creative inventory has it, with its attributes (clutter type etc.).</summary>
        public ItemStack Stack;

        public bool NoIcon;

        public string Value;
    }

    private static List<Entry> index;

    private static string indexLang;

    /// <summary>The world the list was built in: another world has other ids (and maybe other mods), so its list is built anew.</summary>
    private static WeakReference<IWorldAccessor> indexWorld;

    /// <summary>Forgets the list: its stacks hold the world they were built in.</summary>
    public static void ClearIndex()
    {
        index = null;
        indexWorld = null;
    }

    private readonly string title;

    private readonly string current;

    private readonly Action<string> onPicked;

    private List<Entry> results = new List<Entry>();

    private int offset;

    private string query = "";

    /// <summary>What was typed last time, so the window opens with the same search (and list position).</summary>
    private static string lastQuery = "";

    private static int lastOffset;

    private ElementBounds listBounds;

    public override string ToggleKeyCombinationCode => null;

    public override double DrawOrder => 0.25;

    public CollectiblePickerPopup(ICoreClientAPI capi, string title, string current, Action<string> onPicked)
        : base(capi)
    {
        this.title = title ?? "";
        this.current = current ?? "";
        this.onPicked = onPicked;
        query = lastQuery ?? "";
        Search();
        offset = GameMath.Clamp(lastOffset, 0, Math.Max(0, results.Count - Rows));
        Compose();
    }

    // ------------------------------------------------------------------ value helpers (also for scripts)

    /// <summary>The block or item a picker value names, or null (raw text that is no code).</summary>
    public static CollectibleObject Resolve(IWorldAccessor world, string value)
    {
        return ResolveStack(world, value)?.Collectible;
    }

    /// <summary>
    /// The stack a picker value names, with its attributes (clutter, chest types... are one block whose
    /// creative inventory stacks differ by attributes); null for raw text that is no code.
    /// </summary>
    public static ItemStack ResolveStack(IWorldAccessor world, string value)
    {
        if (world == null || string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        value = value.Trim();
        if (value.StartsWith("entity:", StringComparison.OrdinalIgnoreCase))
        {
            return null; // a creature: see ResolveEntity
        }
        string attrJson = null;
        int bar = value.IndexOf('|');
        if (bar >= 0)
        {
            attrJson = value.Substring(bar + 1);
            value = value.Substring(0, bar);
        }
        CollectibleObject c = ResolveCode(world, value);
        if (c == null)
        {
            return null;
        }
        ItemStack stack = StackOf(c);
        if (stack != null && !string.IsNullOrEmpty(attrJson))
        {
            try
            {
                if (new JsonObject(JToken.Parse(attrJson)).ToAttribute() is ITreeAttribute tree)
                {
                    foreach (var kv in tree)
                    {
                        stack.Attributes[kv.Key] = kv.Value;
                    }
                }
            }
            catch
            {
            }
        }
        return stack;
    }

    private static CollectibleObject ResolveCode(IWorldAccessor world, string value)
    {
        bool? block = null;
        if (value.StartsWith("block:", StringComparison.OrdinalIgnoreCase))
        {
            block = true;
            value = value.Substring(6);
        }
        else if (value.StartsWith("item:", StringComparison.OrdinalIgnoreCase))
        {
            block = false;
            value = value.Substring(5);
        }
        try
        {
            AssetLocation loc = new AssetLocation(value);
            CollectibleObject c = null;
            if (block != false)
            {
                Block b = world.GetBlock(loc);
                if (b != null && b.Id != 0)
                {
                    c = b;
                }
            }
            if (c == null && block != true)
            {
                Item it = world.GetItem(loc);
                if (it != null && it.Id != 0)
                {
                    c = it;
                }
            }
            return c;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The name a picker value is shown by: the thing's name in the game's language, or the text itself.</summary>
    public static string DisplayName(ICoreClientAPI capi, string value)
    {
        EntityProperties ent = ResolveEntity(capi?.World, value);
        if (ent != null)
        {
            return EntityName(ent.Code);
        }
        foreach (var x in ExtraShapes)
        {
            if (string.Equals(x.path, value?.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return Lang.L(x.en, x.ru);
            }
        }
        // a model file chosen from the list: its file name
        string v = value?.Trim() ?? "";
        if (v.Contains(":") && v.Contains("/") && !v.Contains("|") && ResolveStack(capi?.World, v) == null)
        {
            return v.Substring(v.LastIndexOf('/') + 1) + " (" + Lang.L("model", "модель") + ")";
        }
        ItemStack s = ResolveStack(capi?.World, value);
        if (s == null)
        {
            return value ?? "";
        }
        string n = NameOf(s);
        if (s.Collectible is Vintagestory.GameContent.BlockTapestry bt && s.Attributes.GetBool("whole"))
        {
            n += Lang.L(" — whole", " — целиком");
        }
        else if (s.Collectible is Vintagestory.GameContent.BlockTapestry bt2)
        {
            try
            {
                string section = bt2.GetWordedSection(new DummySlot(s), capi.World);
                if (!string.IsNullOrWhiteSpace(section) && section != "unknown")
                {
                    n += " — " + section;
                }
            }
            catch
            {
            }
        }
        return n;
    }

    private static ItemStack StackOf(CollectibleObject c)
    {
        if (c is Block b)
        {
            return new ItemStack(b);
        }
        if (c is Item i)
        {
            return new ItemStack(i);
        }
        return null;
    }

    private static string NameOf(ItemStack s)
    {
        try
        {
            string n = s?.GetName();
            if (!string.IsNullOrWhiteSpace(n))
            {
                return n;
            }
        }
        catch
        {
        }
        return s?.Collectible?.Code?.ToString() ?? "?";
    }

    /// <summary>"block:domain:path", plus "|{attributes json}" when the stack has attributes.</summary>
    private static string ValueOf(ItemStack s)
    {
        string v = (s.Class == EnumItemClass.Block ? "block:" : "item:") + s.Collectible.Code.ToString();
        try
        {
            if (s.Attributes != null && s.Attributes.Count > 0)
            {
                v += "|" + s.Attributes.ToJsonToken();
            }
        }
        catch
        {
        }
        return v;
    }

    private static Entry MakeEntry(ItemStack s, bool creative)
    {
        string n = NameOf(s);
        string code = s.Collectible.Code.ToString();
        string type = "";
        try
        {
            type = s.Attributes?.GetString("type") ?? "";
        }
        catch
        {
        }
        return new Entry
        {
            Stack = s,
            Name = n,
            Code = code + (type.Length > 0 ? " · " + type : ""),
            NameLow = n.ToLowerInvariant(),
            Hay = (n + " " + code + " " + type).ToLowerInvariant(),
            Creative = creative,
            Value = ValueOf(s)
        };
    }

    /// <summary>
    /// Every block and item; a thing with creative inventory stacks (clutter, chests, bookshelves... are one
    /// block whose stacks differ by attributes) gets one entry per stack, like the creative inventory and the handbook.
    /// </summary>
    private List<Entry> Index()
    {
        string lang = Vintagestory.API.Config.Lang.CurrentLocale ?? "";
        if (index != null && indexLang == lang && indexWorld != null && indexWorld.TryGetTarget(out IWorldAccessor w) && ReferenceEquals(w, capi.World))
        {
            return index;
        }
        List<Entry> list = new List<Entry>();
        HashSet<string> seen = new HashSet<string>();
        void Add(CollectibleObject c)
        {
            if (c == null || c.Id == 0 || c.Code == null)
            {
                return;
            }
            if (c is Vintagestory.GameContent.BlockTapestry bt)
            {
                AddTapestry(bt, list, seen);
                return;
            }
            bool any = false;
            try
            {
                if (c.CreativeInventoryStacks != null)
                {
                    foreach (CreativeTabAndStackList tab in c.CreativeInventoryStacks)
                    {
                        if (tab?.Stacks == null)
                        {
                            continue;
                        }
                        foreach (JsonItemStack js in tab.Stacks)
                        {
                            ItemStack s = js?.ResolvedItemstack;
                            if (s?.Collectible == null)
                            {
                                continue;
                            }
                            s = s.Clone();
                            s.StackSize = 1;
                            Entry e = MakeEntry(s, creative: true);
                            if (seen.Add(e.Value))
                            {
                                list.Add(e);
                            }
                            any = true;
                        }
                    }
                }
                if (!any)
                {
                    ItemStack s = StackOf(c);
                    if (s != null)
                    {
                        Entry e = MakeEntry(s, c.CreativeInventoryTabs != null && c.CreativeInventoryTabs.Length > 0);
                        if (seen.Add(e.Value))
                        {
                            list.Add(e);
                        }
                    }
                }
            }
            catch
            {
            }
        }
        foreach (Block b in capi.World.Blocks)
        {
            Add(b);
        }
        foreach (Item it in capi.World.Items)
        {
            Add(it);
        }
        AddEntities(list, seen);
        foreach (var x in ExtraShapes)
        {
            string name = Lang.L(x.en, x.ru);
            Entry e = new Entry
            {
                Name = name,
                Code = x.path + " · " + Lang.L("model", "модель"),
                NameLow = name.ToLowerInvariant(),
                Hay = (name + " " + x.path + " " + x.hay).ToLowerInvariant(),
                Creative = true,
                NoIcon = true,
                Value = x.path
            };
            if (seen.Add(e.Value))
            {
                list.Add(e);
            }
        }
        AddLooseShapes(list, seen);
        indexLang = lang;
        indexWorld = new WeakReference<IWorldAccessor>(capi.World);
        return index = list;
    }

    /// <summary>
    /// Creatures and other entities (bosses, traders, boats...): value "entity:domain:path". The icon is the
    /// creature's spawn item when there is one.
    /// </summary>
    private void AddEntities(List<Entry> list, HashSet<string> seen)
    {
        try
        {
            foreach (EntityProperties props in capi.World.EntityTypes)
            {
                if (props?.Code == null || props.Client?.Shape?.Base == null)
                {
                    continue;
                }
                string code = props.Code.ToString();
                string name = EntityName(props.Code);
                Item spawn = null;
                try
                {
                    spawn = capi.World.GetItem(new AssetLocation(props.Code.Domain, "creature-" + props.Code.Path));
                }
                catch
                {
                }
                string word = Lang.L("creature", "существо");
                Entry e = new Entry
                {
                    Name = name,
                    Code = code + " · " + word,
                    NameLow = name.ToLowerInvariant(),
                    Hay = (name + " " + code + " " + word + " entity").ToLowerInvariant(),
                    Creative = true,
                    Stack = (spawn != null && spawn.Id != 0) ? new ItemStack(spawn) : null,
                    Value = "entity:" + code
                };
                e.NoIcon = e.Stack == null;
                if (seen.Add(e.Value))
                {
                    list.Add(e);
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Models the game draws without any block, item or creature behind them (the value is the shape path,
    /// which the game model generator loads directly).
    /// </summary>
    private static readonly (string path, string en, string ru, string hay)[] ExtraShapes =
    {
        ("game:entity/lore/supermech/thunderlord", "Thunderlord (the giant walking in temporal storms)", "Повелитель грома (великан, что бродит во время шторма)", "supermech storm шторм буря великан гигант"),
    };

    /// <summary>"domain:path" of a shape as blocks / items / entities name it (no "shapes/", no ".json").</summary>
    private static string ShapeKey(AssetLocation loc)
    {
        if (loc == null)
        {
            return null;
        }
        string p = loc.Path ?? "";
        if (p.StartsWith("shapes/"))
        {
            p = p.Substring(7);
        }
        if (p.EndsWith(".json"))
        {
            p = p.Substring(0, p.Length - 5);
        }
        return (loc.Domain + ":" + p).ToLowerInvariant();
    }

    private static void AddShapeKeys(CompositeShape cs, HashSet<string> into)
    {
        if (cs?.Base == null)
        {
            return;
        }
        into.Add(ShapeKey(cs.Base));
        if (cs.Alternates != null)
        {
            foreach (CompositeShape a in cs.Alternates)
            {
                AddShapeKeys(a, into);
            }
        }
        if (cs.Overlays != null)
        {
            foreach (CompositeShape o in cs.Overlays)
            {
                AddShapeKeys(o, into);
            }
        }
    }

    /// <summary>
    /// Every model file of the game and the mods that no block, item or creature uses as its own shape: models
    /// the game draws by itself (the storm giant...), parts and props. Named by their file path, listed after
    /// the real things (they have no name in the game's language).
    /// </summary>
    private void AddLooseShapes(List<Entry> list, HashSet<string> seen)
    {
        try
        {
            var used = new HashSet<string>();
            foreach (Block b in capi.World.Blocks)
            {
                if (b == null || b.Id == 0)
                {
                    continue;
                }
                AddShapeKeys(b.Shape, used);
                AddShapeKeys(b.ShapeInventory, used);
            }
            foreach (Item it in capi.World.Items)
            {
                if (it != null && it.Id != 0)
                {
                    AddShapeKeys(it.Shape, used);
                }
            }
            foreach (EntityProperties props in capi.World.EntityTypes)
            {
                AddShapeKeys(props?.Client?.Shape, used);
            }
            string word = Lang.L("model", "модель");
            foreach (AssetLocation loc in capi.Assets.GetLocations("shapes/"))
            {
                if (loc?.Path == null || !loc.Path.EndsWith(".json"))
                {
                    continue;
                }
                string key = ShapeKey(loc);
                if (used.Contains(key))
                {
                    continue;
                }
                string value = loc.Domain + ":" + loc.Path.Substring(7, loc.Path.Length - 12);
                string leaf = value.Substring(value.LastIndexOf('/') + 1);
                string name = leaf + " (" + word + ")";
                Entry e = new Entry
                {
                    Name = name,
                    Code = value,
                    NameLow = name.ToLowerInvariant(),
                    Hay = (name + " " + value + " model shape").ToLowerInvariant(),
                    Creative = false,
                    NoIcon = true,
                    Value = value
                };
                if (seen.Add(e.Value))
                {
                    list.Add(e);
                }
            }
        }
        catch
        {
        }
    }

    /// <summary>An entity's name as the game shows it, or its code.</summary>
    public static string EntityName(AssetLocation code)
    {
        foreach (string key in new[] { "item-creature-", "prefixandcreature-" })
        {
            string k = code.Domain + ":" + key + code.Path;
            string v = Vintagestory.API.Config.Lang.GetIfExists(k);
            if (!string.IsNullOrWhiteSpace(v) && v != k)
            {
                return char.ToUpper(v[0]) + v.Substring(1);
            }
        }
        return code.ToShortString();
    }

    /// <summary>The entity type a picker value "entity:domain:path" names, or null.</summary>
    public static EntityProperties ResolveEntity(IWorldAccessor world, string value)
    {
        if (world == null || value == null || !value.StartsWith("entity:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        try
        {
            return world.GetEntityType(new AssetLocation(value.Substring(7).Trim()));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The pieces of a tapestry / wall carving of size "WxH" (from the block's "sizes" attribute): the type
    /// suffix of each and its place in blocks (dx to the right, dy down), as BlockTapestry lays them out.
    /// </summary>
    public static List<(string suffix, int dx, int dy)> TapestryLayout(string size)
    {
        var list = new List<(string, int, int)>();
        int w = 1, h = 1;
        string[] p = (size ?? "1x1").Split('x');
        if (p.Length == 2)
        {
            int.TryParse(p[0], out w);
            int.TryParse(p[1], out h);
        }
        w = Math.Max(1, w);
        h = Math.Max(1, h);
        if (w == 1 && h == 1)
        {
            list.Add(("", 0, 0));
        }
        else if (w > 1 && h > 1)
        {
            for (int r = 1; r <= h; r++)
            {
                for (int c = 1; c <= w; c++)
                {
                    list.Add((r.ToString() + c.ToString(), c - 1, r - 1));
                }
            }
        }
        else
        {
            for (int n = 1; n <= Math.Max(w, h); n++)
            {
                list.Add((n.ToString(), w > 1 ? n - 1 : 0, h > 1 ? n - 1 : 0));
            }
        }
        return list;
    }

    /// <summary>
    /// Tapestries and wall carvings are kept out of the creative inventory: their kinds are the block's "sizes"
    /// attribute, each cut into pieces. Every piece is listed, and every picture of several pieces also whole
    /// (attributes type = the picture's code, whole = true). One orientation only (the north one).
    /// </summary>
    private void AddTapestry(Vintagestory.GameContent.BlockTapestry bt, List<Entry> list, HashSet<string> seen)
    {
        string side = bt.Variant?["side"];
        if (side != null && side != "north")
        {
            return;
        }
        JsonObject sizes = bt.Attributes?["sizes"];
        if (sizes == null || !sizes.Exists || !(sizes.Token is JObject obj))
        {
            return;
        }
        foreach (JProperty prop in obj.Properties())
        {
            string baseCode = prop.Name;
            List<(string suffix, int dx, int dy)> layout = TapestryLayout(prop.Value?.ToString());
            if (layout.Count > 1)
            {
                ItemStack whole = new ItemStack(bt);
                whole.Attributes.SetString("type", baseCode);
                whole.Attributes.SetBool("whole", true);
                Entry e = MakeEntry(whole, creative: true);
                e.Name += Lang.L(" — whole", " — целиком");
                e.NameLow = e.Name.ToLowerInvariant();
                e.Hay = (e.Name + " " + bt.Code + " " + baseCode).ToLowerInvariant();
                e.Stack = IconStack(whole);
                if (seen.Add(e.Value))
                {
                    list.Add(e);
                }
            }
            foreach (var piece in layout)
            {
                ItemStack s = new ItemStack(bt);
                s.Attributes.SetString("type", baseCode + piece.suffix);
                Entry e = MakeEntry(s, creative: true);
                if (layout.Count > 1)
                {
                    try
                    {
                        string section = bt.GetWordedSection(new DummySlot(s), capi.World);
                        if (!string.IsNullOrWhiteSpace(section))
                        {
                            e.Name += " — " + section;
                            e.NameLow = e.Name.ToLowerInvariant();
                            e.Hay = (e.Name + " " + bt.Code + " " + baseCode + piece.suffix).ToLowerInvariant();
                        }
                    }
                    catch
                    {
                    }
                }
                if (seen.Add(e.Value))
                {
                    list.Add(e);
                }
            }
        }
    }

    /// <summary>A whole tapestry has no texture of its own: its icon is the first piece.</summary>
    private static ItemStack IconStack(ItemStack s)
    {
        if (s?.Collectible is Vintagestory.GameContent.BlockTapestry bt && s.Attributes.GetBool("whole"))
        {
            string type = s.Attributes.GetString("type", "");
            string size = bt.Attributes?["sizes"]?[type]?.AsString();
            ItemStack icon = new ItemStack(bt);
            icon.Attributes.SetString("type", type + TapestryLayout(size)[0].suffix);
            return icon;
        }
        return s;
    }

    // ------------------------------------------------------------------ search

    /// <summary>
    /// Every block and item whose name or code has all the typed words. Things from the creative inventory
    /// come first; then a name that is the query, starts with it, has a word starting with it; then shorter names.
    /// </summary>
    private void Search()
    {
        offset = 0;
        string q = (query ?? "").Trim().ToLowerInvariant();
        if (q.Length == 0)
        {
            results = new List<Entry>();
            if (ResolveEntity(capi.World, current) != null)
            {
                foreach (Entry en in Index())
                {
                    if (string.Equals(en.Value, current, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(en);
                        break;
                    }
                }
                return;
            }
            ItemStack cur = ResolveStack(capi.World, current);
            if (cur != null)
            {
                Entry e = MakeEntry(cur, creative: true);
                e.Name = DisplayName(capi, current);
                e.Stack = IconStack(cur);
                e.Value = current;
                results.Add(e);
            }
            return;
        }
        string[] words = q.Split(new char[1] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        List<(Entry e, int rank)> found = new List<(Entry, int)>();
        foreach (Entry e in Index())
        {
            bool all = true;
            foreach (string w in words)
            {
                if (!e.Hay.Contains(w))
                {
                    all = false;
                    break;
                }
            }
            if (!all)
            {
                continue;
            }
            int rank;
            if (e.NameLow == q)
            {
                rank = 0;
            }
            else if (e.NameLow.StartsWith(q))
            {
                rank = 1;
            }
            else if (e.NameLow.Contains(" " + words[0]) || e.NameLow.Contains("(" + words[0]))
            {
                rank = 2;
            }
            else if (e.NameLow.Contains(words[0]))
            {
                rank = 3;
            }
            else
            {
                rank = 4; // only the code matches
            }
            if (!e.Creative)
            {
                rank += 10;
            }
            found.Add((e, rank));
        }
        found.Sort((x, y) =>
        {
            int c = x.rank.CompareTo(y.rank);
            if (c != 0)
            {
                return c;
            }
            c = x.e.Name.Length.CompareTo(y.e.Name.Length);
            return c != 0 ? c : string.Compare(x.e.Name, y.e.Name, StringComparison.OrdinalIgnoreCase);
        });
        results = new List<Entry>(found.Count);
        foreach (var f in found)
        {
            results.Add(f.e);
        }
    }

    // ------------------------------------------------------------------ window

    private void Compose()
    {
        ElementBounds dlg = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
        int h = ListY + Rows * RowH + 54;
        ElementBounds bg = ElementBounds.Fixed(0.0, 0.0, W, h);
        listBounds = ElementBounds.Fixed(15.0, ListY, W - 30, Rows * RowH);
        CairoFont note = CairoFont.WhiteDetailText().WithColor(new double[4] { 0.65, 0.75, 0.85, 0.9 });
        string t = title.Length > 50 ? title.Substring(0, 49) + "…" : title;
        GuiComposer c = capi.Gui.CreateCompo("autochisel_itempicker", dlg).AddShadedDialogBG(bg).AddDialogTitleBar(t, delegate
        {
            TryClose();
        })
            .AddTextInput(ElementBounds.Fixed(15.0, 44.0, W - 30, 30.0), OnQueryChanged, CairoFont.TextInput(), "search")
            .AddDynamicText("", note, ElementBounds.Fixed(15.0, 80.0, W - 30, 18.0), "found");
        c.AddInset(listBounds, 2);
        CairoFont rowFont = CairoFont.WhiteSmallishText();
        for (int i = 0; i < Rows; i++)
        {
            c.AddDynamicText("", rowFont, ElementBounds.Fixed(24.0 + RowH + 4, ListY + i * RowH + 7, W - 56 - RowH, RowH - 6), "row" + i);
        }
        c.AddSmallButton(Lang.L("Cancel", "Отмена"), delegate
        {
            TryClose();
            return true;
        }, ElementBounds.Fixed(W - 15 - 140, h - 44, 140.0, 32.0), EnumButtonStyle.Normal, "btnCancel");
        SingleComposer = c.Compose();
        GuiElementTextInput input = SingleComposer.GetTextInput("search");
        input?.SetPlaceHolderText(Lang.L("Type a name or code…", "Введите название или код…"));
        input?.SetValue(query, setCaretPosToEnd: true);
        SingleComposer.FocusElement(input?.TabIndex ?? 0);
        FillRows();
    }

    private void OnQueryChanged(string text)
    {
        if (text == query)
        {
            return;
        }
        query = text ?? "";
        lastQuery = query;
        Search();
        lastOffset = 0;
        FillRows();
    }

    private void FillRows()
    {
        if (SingleComposer == null)
        {
            return;
        }
        for (int i = 0; i < Rows; i++)
        {
            int k = offset + i;
            string text = "";
            if (k < results.Count)
            {
                Entry e = results[k];
                bool cur = string.Equals(e.Value, current, StringComparison.OrdinalIgnoreCase);
                text = (cur ? "> " : "") + e.Name + "   (" + e.Code + ")";
            }
            SingleComposer.GetDynamicText("row" + i)?.SetNewText(text);
        }
        string found;
        if ((query ?? "").Trim().Length == 0)
        {
            found = Lang.L("Type part of a block's or item's name — the list fills as you type. Click one to choose it.", "Введите часть названия блока или предмета — список подберётся сам. Нажмите на нужный, чтобы выбрать.");
        }
        else if (results.Count == 0)
        {
            found = Lang.L("Nothing found. Enter keeps the text as typed (a model path also works).", "Ничего не найдено. Enter оставит текст как есть (подходит и путь к модели).");
        }
        else
        {
            found = string.Format(Lang.L("Found: {0} · Enter takes the first", "Найдено: {0} · Enter — первый"), results.Count) + ((results.Count > Rows) ? Lang.L(" · wheel scrolls", " · прокрутка колесом") : "");
        }
        SingleComposer.GetDynamicText("found")?.SetNewText(found);
    }

    private void Pick(string value)
    {
        Action<string> cb = onPicked;
        TryClose();
        cb?.Invoke(value);
    }

    private int RowAt(double x, double y)
    {
        if (listBounds == null || x < listBounds.absX || x >= listBounds.absX + listBounds.OuterWidth || y < listBounds.absY || y >= listBounds.absY + listBounds.OuterHeight)
        {
            return -1;
        }
        int i = (int)((y - listBounds.absY) / GuiElement.scaled(RowH));
        return (i >= 0 && i < Rows) ? i : -1;
    }

    public override void OnKeyDown(KeyEvent args)
    {
        if (args.KeyCode == (int)GlKeys.Enter || args.KeyCode == (int)GlKeys.KeypadEnter)
        {
            args.Handled = true;
            if (results.Count > 0)
            {
                Pick(results[0].Value);
            }
            else if ((query ?? "").Trim().Length > 0)
            {
                Pick(query.Trim());
            }
            return;
        }
        base.OnKeyDown(args);
    }

    public override void OnMouseDown(MouseEvent args)
    {
        int i = RowAt(args.X, args.Y);
        if (i >= 0)
        {
            args.Handled = true;
            int k = offset + i;
            if (k < results.Count)
            {
                Pick(results[k].Value);
            }
            return;
        }
        base.OnMouseDown(args);
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (RowAt(capi.Input.MouseX, capi.Input.MouseY) >= 0 || results.Count > Rows)
        {
            int max = Math.Max(0, results.Count - Rows);
            int step = (args.delta > 0) ? -3 : 3;
            int next = GameMath.Clamp(offset + step, 0, max);
            if (next != offset)
            {
                offset = next;
                lastOffset = offset;
                FillRows();
            }
            args.SetHandled();
            return;
        }
        base.OnMouseWheel(args);
    }

    public override void OnRenderGUI(float deltaTime)
    {
        base.OnRenderGUI(deltaTime);
        if (listBounds == null)
        {
            return;
        }
        double rh = GuiElement.scaled(RowH);
        int hover = RowAt(capi.Input.MouseX, capi.Input.MouseY);
        if (hover >= 0 && offset + hover < results.Count)
        {
            capi.Render.RenderRectangle((float)listBounds.absX, (float)(listBounds.absY + hover * rh), 60f, (float)listBounds.OuterWidth, (float)rh, ColorUtil.ToRgba(60, 140, 180, 255));
        }
        // the things' icons, as in the inventory
        for (int i = 0; i < Rows; i++)
        {
            int k = offset + i;
            if (k >= results.Count)
            {
                break;
            }
            Entry e = results[k];
            if (e.NoIcon)
            {
                continue;
            }
            try
            {
                if (e.Stack == null)
                {
                    e.NoIcon = true;
                    continue;
                }
                double cx = listBounds.absX + GuiElement.scaled(9.0) + rh / 2.0;
                double cy = listBounds.absY + i * rh + rh / 2.0;
                capi.Render.RenderItemstackToGui(new DummySlot(e.Stack), cx, cy, 120.0, (float)(rh * 0.55), ColorUtil.WhiteArgb, shading: true, rotate: false, showStackSize: false);
            }
            catch
            {
                e.NoIcon = true;
            }
        }
    }

    public override bool CaptureAllInputs()
    {
        return true;
    }
}
