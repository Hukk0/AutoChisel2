using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AutomaticChiselling;
using SkiaSharp;

/// <summary>
/// Генератор текста в вокселях.
/// Шрифты (.ttf / .otf) клади в autochisel/fonts/ — папка создаётся автоматически.
///
/// Особенности:
///   - Выбор шрифта из папки autochisel/fonts/
///   - Размер шрифта, глубина по Z
///   - Обводка с отдельным цветом (palette slot 2), текст — palette slot 1
///   - Двухцветность: Material Mapping позволяет назначить разные блоки
///     на текст и обводку
/// </summary>
public class TextGenerator : IShapeGenerator
{
    public string Name        => "Text";
    public string DisplayName => Lang.L("Text", "Текст");
    public string Description => Lang.L(
        "Renders text as voxels. Drop .ttf/.otf fonts into autochisel/fonts/, " +
        "then pick a font here. Outline uses a separate palette slot for two-color mapping.",
        "Делает текст из вокселей. Положите шрифты .ttf/.otf в autochisel/fonts/ и выберите " +
        "шрифт здесь. Обводка — отдельный цвет палитры, ей можно назначить другой блок.");

    public string AssetFolderName => "fonts";

    public GeneratorAction Action => GeneratorAction.Save;

    public bool SupportsColorPicker => true;

    public ShapeParameter[] Parameters
    {
        get
        {
            string[] paths = GeneratorAssets.ListFiles("fonts");
            var supported = new[] { ".ttf", ".otf" };
            var names = paths
                .Where(f => supported.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .Select(Path.GetFileName)
                .OrderBy(n => n)
                .ToArray();

            string[] fontDropdown;
            string[] fontLabels;
            string fontDefault;
            if (names.Length == 0)
            {
                const string none = "(no fonts — drop .ttf into autochisel/fonts/)";
                fontDropdown = new[] { none };
                fontLabels   = new[] { Lang.L(none, "(нет шрифтов — положите .ttf в autochisel/fonts/)") };
                fontDefault  = fontDropdown[0];
            }
            else
            {
                fontDropdown = names;
                fontLabels   = names;
                fontDefault  = names[0];
            }

            return new[]
            {
                // Текст
                new ShapeParameter {
                    Id = "text", Label = Lang.L("Text", "Текст"),
                    Type = ParameterType.TextInput,
                    Default = "Hello", MaxLength = 64, Placeholder = Lang.L("Enter text", "Введите текст")
                },

                // Шрифт
                new ShapeParameter {
                    Id = "font", Label = Lang.L("Font", "Шрифт"),
                    Type = ParameterType.Dropdown,
                    Default = fontDefault, DropdownValues = fontDropdown, DropdownLabels = fontLabels
                },

                // Размер шрифта
                new ShapeParameter {
                    Id = "font_size", Label = Lang.L("Font size", "Размер шрифта"),
                    Default = 32, Min = 8, Max = 16384
                },

                // Глубина по Z
                new ShapeParameter {
                    Id = "depth", Label = Lang.L("Depth", "Глубина"),
                    Default = 4, Min = 1, Max = 16384
                },

                // Обводка — 0 = выключена
                new ShapeParameter {
                    Id = "outline", Label = Lang.L("Outline thickness", "Толщина обводки"),
                    Default = 0, Min = 0, Max = 2048
                },
           
            };
        }
    }

    public GeneratedShape Generate(Dictionary<string, object> p)
    {
        string text     = p.GetString("text",    "Hello");
        string fontFile = p.GetString("font",    "");
        int fontSize    = Math.Max(8,  Math.Min(16384, p.GetInt("font_size", 32)));
        int depth       = Math.Max(1,  Math.Min(16384, p.GetInt("depth",     4)));
        int outline     = Math.Max(0,  Math.Min(2048, p.GetInt("outline",   0)));

        int tR = Math.Max(0, Math.Min(255, p.GetInt("text_r", 255)));
        int tG = Math.Max(0, Math.Min(255, p.GetInt("text_g", 255)));
        int tB = Math.Max(0, Math.Min(255, p.GetInt("text_b", 255)));
        int oR = Math.Max(0, Math.Min(255, p.GetInt("out_r",  30)));
        int oG = Math.Max(0, Math.Min(255, p.GetInt("out_g",  30)));
        int oB = Math.Max(0, Math.Min(255, p.GetInt("out_b",  30)));
        int canvasWidth = Math.Max(0, p.GetInt("canvas_width", 0));
        string align    = p.GetString("align", "Left");

        if (string.IsNullOrEmpty(text)) text = " ";

        // 1. Загрузка шрифта через SkiaSharp
        SKTypeface typeface = null;
        if (!string.IsNullOrEmpty(fontFile))
        {
            string fontPath = Path.Combine(GeneratorAssets.FolderPath("fonts"), fontFile);
            if (File.Exists(fontPath))
            {
                try { typeface = SKTypeface.FromFile(fontPath); }
                catch { typeface = null; }
            }
        }
        if (typeface == null)
            typeface = SKTypeface.Default;

        // 2. Замер текста для определения размера bitmap
        int pad = outline + 2;
        SKRect textBounds = SKRect.Empty;
        using (var measurePaint = MakePaint(typeface, fontSize, SKColors.White, 0))
            measurePaint.MeasureText(text, ref textBounds);

        // textBounds.Left бывает отрицательным (bearing) — учитываем в реальной ширине блока
        int textPixelW = (int)Math.Ceiling(textBounds.Width + Math.Max(0, -textBounds.Left)) + pad * 2;
        int bmpH       = Math.Max(1, (int)Math.Ceiling(textBounds.Height - textBounds.Top) + pad * 2);

        // Если canvas_width задан и больше текста — используем его, иначе авто
        int bmpW = (canvasWidth > 0 && canvasWidth > textPixelW) ? canvasWidth : textPixelW;

        // Базовая позиция рисования при выравнивании влево
        float baseDrawX = pad - textBounds.Left;
        float drawY     = pad - textBounds.Top;
        int offsetX;
        switch (align)
        {
            case "Center": offsetX = (bmpW - textPixelW) / 2; break;
            case "Right":  offsetX = bmpW - textPixelW;       break;
            default:       offsetX = 0;                        break; // Left
        }

        float drawX = baseDrawX + offsetX;

        // 3. Крупный текст рисуем полосами по ширине: одна картинка на весь текст при крупном шрифте не помещается в память.
        // Маска полосы: 0 = пусто, 1 = текст, 2 = обводка (заливка поверх обводки).
        int StripW = (long)bmpW * bmpH <= 64L * 1024 * 1024 ? bmpW : 1024;
        void Strips(Action<int, int, byte[]> use)
        {
            var mask = new byte[StripW * bmpH];
            using (var bmp = new SKBitmap(StripW, bmpH, SKColorType.Rgba8888, SKAlphaType.Premul))
            using (var canvas = new SKCanvas(bmp))
            using (var strokePaint = MakePaint(typeface, fontSize, SKColors.White, outline))
            using (var fillPaint = MakePaint(typeface, fontSize, SKColors.White, 0))
                for (int x0 = 0; x0 < bmpW; x0 += StripW)
                {
                    int w = Math.Min(StripW, bmpW - x0);
                    Array.Clear(mask, 0, mask.Length);
                    for (int pass = outline > 0 ? 2 : 1; pass >= 1; pass--)
                    {
                        canvas.Clear(SKColors.Transparent);
                        canvas.DrawText(text, drawX - x0, drawY, pass == 2 ? strokePaint : fillPaint);
                        canvas.Flush();
                        ReadOnlySpan<byte> px = bmp.GetPixelSpan();
                        for (int y = 0; y < bmpH; y++)
                        {
                            int row = y * bmp.RowBytes + 3;      // alpha
                            for (int x = 0; x < w; x++)
                                if (px[row + x * 4] > 64) mask[x * bmpH + y] = (byte)pass;
                        }
                    }
                    use(x0, w, mask);
                }
        }

        // 4. Сначала только считаем, чтобы проверить лимит до траты памяти
        long solid = 0;
        Strips((x0, w, mask) => { for (int i = 0; i < w * bmpH; i++) if (mask[i] != 0) solid++; });
        GeneratorTools.CheckVoxelBudget(solid * depth);

        // 5. Сборка палитры
        var palette = new byte[256][];
        for (int i = 0; i < 256; i++)
            palette[i] = new byte[] { 180, 180, 180, 255 };

        palette[1] = new byte[] { (byte)tR, (byte)tG, (byte)tB, 255 }; // текст
        palette[2] = new byte[] { (byte)oR, (byte)oG, (byte)oB, 255 }; // обводка

        for (int i = 3; i < 255; i++) palette[i] = null;

        // 6. Заполняем вокселя (разреженно: пустой фон не занимает память)
        var shape = GeneratedShape.Sparse();
        shape.Palette = palette;
        Strips((x0, w, mask) =>
        {
            for (int x = 0; x < w; x++)
                for (int y = 0; y < bmpH;)
                {
                    byte idx = mask[x * bmpH + y];
                    int y1 = y + 1;
                    while (y1 < bmpH && mask[x * bmpH + y1] == idx) y1++;
                    // инвертируем Y: bitmap вниз, модель вверх
                    if (idx != 0) shape.FillBox(x0 + x, bmpH - y1, 0, x0 + x + 1, bmpH - y, depth, idx);
                    y = y1;
                }
        });

        // Never dispose the shared default typeface, only one we loaded ourselves.
        if (typeface != SKTypeface.Default) typeface.Dispose();

        return shape;
    }

    // strokeWidth == 0 → Fill; > 0 → Stroke (обводка)
    private static SKPaint MakePaint(SKTypeface tf, int size, SKColor color, int strokeWidth)
    {
        var paint = new SKPaint
        {
            Typeface    = tf,
            TextSize    = size,
            IsAntialias = false,
            Color       = color,
        };

        if (strokeWidth > 0)
        {
            paint.Style       = SKPaintStyle.Stroke;
            paint.StrokeWidth = strokeWidth * 2;
            paint.StrokeCap   = SKStrokeCap.Round;
            paint.StrokeJoin  = SKStrokeJoin.Round;
        }
        else
        {
            paint.Style = SKPaintStyle.Fill;
        }

        return paint;
    }
}
