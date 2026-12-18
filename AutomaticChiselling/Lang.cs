using System;
using System.Collections.Generic;
using System.Linq;

namespace AutomaticChiselling;

public static class Lang
{
	public enum Language
	{
		English,
		Russian
	}

	/// <summary>"Copy AI prompt" text (English). Also the key of its Russian translation in RU.</summary>
	public const string GeneratorPromptEn = "I'm using the \"Auto Chisel 2\" mod for Vintage Story and need a custom shape generator. I've attached README.txt, which documents the IShapeGenerator interface, ShapeParameter, GeneratedShape, the coordinate system (X=width, Y=up, Z=depth) and working examples. Please follow it exactly.\n\nRequirements:\n1. Return ONE self-contained .cs file with a class implementing IShapeGenerator. Use only `using AutomaticChiselling;` and standard .NET libraries: no NuGet packages and no game API.\n2. Make the generator bilingual, English and Russian (see TRANSLATION in the README): wrap DisplayName, Description, Label, Placeholder and DropdownLabels in Lang.L(\"english\", \"russian\").\n3. Keep Name, parameter Ids and DropdownValues in English and untranslated: saved progress uses them and Generate() compares them.\n4. Give every parameter sensible Default/Min/Max values. For large shapes call GeneratorTools.CheckVoxelBudget(count).\n5. Generate() runs on a background thread: don't touch the game from it. Every value between Min and Max has to work; throw only with a readable message that says what to change.\n6. Put helper classes and enums inside the generator class.\n7. If I ask for a house or another building, first ask me to send one of the ready generators the README names for it, and use it as a reference.\n8. Send the complete file, followed by a short list of its parameters.\n\nThe generator should do the following: [DESCRIBE THE SHAPE YOU WANT HERE].";

	private static readonly Dictionary<string, string> RU = new Dictionary<string, string>
	{
		{ "Loading model…", "Загрузка модели…" },
		{ "Loading model… {0}%", "Загрузка модели… {0}%" },
		{ "[Auto Chisel 2] Loading model: {0}%", "[Auto Chisel 2] Загрузка модели: {0}%" },
		{ "Building hologram… {0}%", "Строим голограмму… {0}%" },
		{ "Preparing model…", "Подготовка модели…" },
		{ "Building hologram…", "Строим голограмму…" },
		{ "Generating…", "Генерация…" },
		{ "Generating and saving…", "Генерация и сохранение…" },
		{ "Computing preview…", "Считаем превью…" },
		{ "Loading model stats…", "Загрузка данных моделей…" },
		{ "Loading stats…", "Загрузка данных…" },
		{ "Failed to load (.vox is missing, corrupted, or empty)", "Не удалось загрузить (.vox отсутствует, повреждён или пуст)" },
		{ "No .vox models found.", "Модели .vox не найдены." },
		{ "voxels", "вокселей" },
		{ "voxels total", "вокселей всего" },
		{ "chisel-steel", "стальных зубил" },
		{ "blocks", "блоков" },
		{ "blk", "бл." },
		{ "ops", "операций" },
		{ "assigned", "назначено" },
		{ "Computing stats…", "Считаем статистику…" },
		{ "Generator returned empty result.", "Генератор вернул пустой результат." },
		{ "Generated shape is empty.", "Сгенерированная фигура пуста." },
		{ "Voxelizing…", "Вокселизация…" },
		{ "Saving…", "Сохранение…" },
		{ "[Auto Chisel 2] Saving selection…", "[Auto Chisel 2] Сохраняем выделение…" },
		{ "[Auto Chisel 2] Generating, please wait…", "[Auto Chisel 2] Генерация, подождите…" },
		{ "Copying selection: {0}%", "Копирование выделения: {0}%" },
		{ "Still working on the previous request…", "Предыдущая операция ещё выполняется…" },
		{ "Start", "Старт" },
		{ "Pause", "Пауза" },
		{ "Stop", "Стоп" },
		{ "Center: ON", "Центр: ВКЛ" },
		{ "Center: OFF", "Центр: ВЫКЛ" },
		{ "Voxel-shift mode: ON", "Воксельный сдвиг: ВКЛ" },
		{ "Voxel-shift mode: OFF", "Воксельный сдвиг: ВЫКЛ" },
		{ "Mirror H: ON", "Зеркало Г: ВКЛ" },
		{ "Mirror H: OFF", "Зеркало Г: ВЫКЛ" },
		{ "Mirror V: ON", "Зеркало В: ВКЛ" },
		{ "Mirror V: OFF", "Зеркало В: ВЫКЛ" },
		{ "Carve into blocks: ON — the blocks around are kept", "Резать в блоке: ВКЛ — окружающие блоки сохраняются" },
		{ "Carve into blocks: OFF — extra blocks in the area will be broken", "Резать в блоке: ВЫКЛ — лишние блоки в области будут сломаны" },
		{ "Overlay", "Наложение" },
		{ "Overlay: ON — adds the shape onto the block, keeps the rest", "Наложение: ВКЛ — добавляет фигуру на блок, остальное не трогает" },
		{ "PAUSED", "ПАУЗА" },
		{ "Arrows turn the model, LMB confirms the place", "Стрелки — повернуть, ЛКМ — подтвердить место" },
		{ "Shift: ←→ ↑↓ move, Ctrl+↑↓ depth, LMB confirms the place", "Сдвиг: ←→ ↑↓ — двигать, Ctrl+↑↓ — вглубь, ЛКМ — подтвердить место" },
		{ "Place confirmed — press Start", "Место подтверждено — нажмите Старт" },
		{ "Paused — move closer to the model", "Пауза — подойдите ближе к модели" },
		{ "Take a chisel in your hand", "Возьмите зубило в руку" },
		{ "Take a hammer in your left hand", "Возьмите молот в левую руку" },
		{ "Not in your inventory: '{0}'", "Нет в инвентаре: «{0}»" },
		{ "Wrong side: '{0}', it must face {1}", "Не та сторона: «{0}», нужно лицом на {1}" },
		{ "Wrong side: '{0}', turn the block", "Не та сторона: «{0}», поверните блок" },
		{ "north", "север" },
		{ "south", "юг" },
		{ "east", "восток" },
		{ "west", "запад" },
		{ "Checking, pass {0} — {1} left to fix", "Проверка, проход {0} — осталось исправить: {1}" },
		{ "Waiting for the server — {0} left to fix", "Ждём сервер — осталось исправить: {0}" },
		{ "Put away the item on your cursor — it blocks the work", "Уберите предмет с курсора — он мешает работе" },
		{ "No model loaded", "Модель не загружена" },
		{ "Centering can't be changed while chiselling", "Центровку нельзя менять во время чизлинга" },
		{ "Can't change that while chiselling", "Нельзя менять это во время чизлинга" },
		{ "Centering: ON", "Центровка: ВКЛ" },
		{ "Centering: OFF", "Центровка: ВЫКЛ" },
		{ "Model already complete — nothing to chisel", "Модель уже готова — нечего обрабатывать" },
		{ "Models", "Модели" },
		{ "Generators", "Генераторы" },
		{ "Import OBJ", "Импорт OBJ" },
		{ "Settings", "Настройки" },
		{ "Copy", "Копировать" },
		{ "Load", "Выбрать" },
		{ "Rename (without extension)", "Переименовать (без расширения)" },
		{ "Colors", "Цвета" },
		{ "Preview", "Просмотр" },
		{ "Reset", "Сброс" },
		{ "Inventory", "Инвентарь" },
		{ "All blocks", "Все блоки" },
		{ "Save", "Сохранить" },
		{ "Cancel", "Отмена" },
		{ "Open Folder", "Открыть папку" },
		{ "Clear", "Очистить" },
		{ "ON", "ВКЛ" },
		{ "OFF", "ВЫКЛ" },
		{ "Chisel speed", "Скорость чизлинга" },
		{ "Singleplayer", "Одиночная игра" },
		{ "Multiplayer", "Мультиплеер" },
		{ "  ← active", "  ← активен" },
		{ "  Max ops per tick", "  Макс. операций за тик" },
		{ "  Initial ops per tick", "  Начальных операций за тик" },
		{ "Adaptive speed", "Адаптивная скорость" },
		{ "Reach distance", "Дистанция взаимодействия" },
		{ "Max blocks", "Макс. блоков" },
		{ "Language", "Язык" },
		{ "English", "English" },
		{ "Russian", "Русский" },
		{ "Running in SINGLEPLAYER. Editing values for the SP track below.", "Одиночный режим. Редактируем значения для одиночной игры." },
		{ "Running in MULTIPLAYER. Editing values for the MP track below.", "Мультиплеер. Редактируем значения для мультиплеера." },
		{ "Ops per tick = how many chisel packets the mod sends per tick. Higher = faster, but can lag or desync on a busy server.", "Операций за тик = сколько пакетов мод отправляет за один игровой тик. Больше = быстрее, но возможны лаги/рассинхрон на нагруженном сервере." },
		{ "Changes apply on the next Start / Resume. Current run keeps its speed.", "Изменения применяются при следующем Старте/Возобновлении. Текущая сессия сохраняет свою скорость." },
		{ "Carve mode throttle", "Замедление режима «В блок»" },
		{ "Auto-throttle carve mode", "Авто-замедление «В блок»" },
		{ "\"Carve into block\" mode sends 2× the packets per voxel and is sensitive to drops. Auto-throttle halves the speed to keep results clean. Turn off if your server can handle the full rate.", "Режим «В блок» отправляет в 2 раза больше пакетов на воксель и чувствителен к их потерям. Авто-замедление снижает скорость вдвое для чистого результата. Отключите, если ваш сервер выдерживает полную скорость." },
		{ "• Adaptive ON: speed starts at \"Initial\" and ramps up by 1 every 20 successful ticks until it reaches Max. MP lag halves the rate.", "• Адаптив ВКЛ: скорость стартует с «Начальная» и увеличивается на 1 каждые 20 успешных тиков до «Макс». Лаги в мультиплеере уменьшают её вдвое." },
		{ "• Adaptive OFF: speed stays locked at \"Initial\". Use this for slow servers or when you need a predictable rate.", "• Адаптив ВЫКЛ: скорость зафиксирована на «Начальная». Полезно для медленных серверов или предсказуемой скорости." },
		{ "Model previews", "Превью моделей" },
		{ "Automatically renders a 3D thumbnail for every model in the list as it scrolls into view. With a large model library this can spike GPU/CPU load each time the browser opens. Turn off to skip auto-rendering; click a thumbnail slot to render it on demand instead.", "Автоматически рендерит 3D-превью для каждой модели в списке по мере прокрутки. При большой библиотеке моделей это может создавать нагрузку на GPU/CPU каждый раз при открытии окна. Отключите, чтобы пропустить авто-рендер; кликните по слоту превью, чтобы отрисовать его вручную." },
		{ "Auto-render previews", "Авто-рендер превью" },
		{ "Breaking extra blocks", "Ломание лишних блоков" },
		{ "Break extra blocks", "Ломать лишние блоки" },
		{ "Blocks per second (singleplayer)", "Блоков в секунду (одиночная)" },
		{ "Blocks per second (multiplayer)", "Блоков в секунду (сервер)" },
		{ "Pause at server delay, ms", "Пауза при задержке сервера, мс" },
		{ "Ops per second (singleplayer)", "Операций в секунду (одиночная)" },
		{ "Ops per second (multiplayer)", "Операций в секунду (сервер)" },
		{ "How many chisel operations are sent per second. Higher = faster, but can lag or desync on a busy server. The row for the current game is highlighted.", "Сколько операций зубила отправлять в секунду. Больше — быстрее, но на загруженном сервере возможны лаги и рассинхрон. Строка для текущей игры подсвечена." },
		{ "Before chiselling, the mod breaks every block inside the model's box that is not part of the model (top layer first). Blocks the tool in hand is too weak for, and claimed land, are skipped. Turn off if the area is already clear.", "Перед резьбой мод ломает все блоки в коробке модели, которых нет в самой модели (начиная с верхнего слоя). Блоки, которые инструмент в руке не берёт, и чужой приват пропускаются. Выключите, если область уже пустая." },
		{ "Breaking and chiselling pause while the server has not answered for longer than this, and go on by themselves once it answers again.", "Ломание и резьба встают на паузу, пока сервер не отвечает дольше этого времени, и сами продолжаются, когда он снова отвечает." },
		{ "Paused — server delay {0} ms", "Пауза — задержка сервера {0} мс" },
		{ "Skipped {0} blocks: the tool in hand is too weak for them, or the land is claimed.", "Пропущено блоков: {0} — инструмент в руке слишком слабый для них или это приват." },
		{ "Before chiselling, the mod breaks every block inside the model's box that is not part of the model (top layer first). Turn off if the area is already clear or you want to clear it yourself.", "Перед резьбой мод ломает все блоки в коробке модели, которых нет в самой модели (начиная с верхнего слоя). Выключите, если область уже пустая или вы расчищаете её сами." },
		{ "Breaking", "Ломание" },
		{ "Chiselling", "Резьба" },
		{ "Checking", "Проверка" },
		{ "Fixing, pass {0}", "Исправление, проход {0}" },
		{ "[Auto Chisel 2] {0} blocks could not be chiselled (the server refused them), e.g. at {1}, {2}, {3}.", "[Auto Chisel 2] {0} блоков не удалось превратить в блоки для резьбы (сервер отказал), например {1}, {2}, {3}." },
		{ "[Auto Chisel 2] Stop chiselling before loading another model.", "[Auto Chisel 2] Остановите резьбу, прежде чем загружать другую модель." },
		{ "Blocks are not breaking — the server rejects it. Skipping the breaking step.", "Блоки не ломаются — сервер отклоняет ломание. Пропускаю этап ломания." },
		{ "Could not break {0} blocks — they stay in place.", "Не удалось сломать блоков: {0} — они остались на месте." },
		{ "Assign Materials", "Назначить блоки" },
		{ "Auto: from inventory", "Авто: из инвентаря" },
		{ "Auto: from all blocks", "Авто: из всех блоков" },
		{ "Closest atlas-color match per palette slot.", "Подбор по ближайшему цвету текстуры для каждого слота палитры." },
		{ "Auto-pick blocks closest to the model's colours:", "Авто-подбор блоков по цветам модели:" },
		{ "— not assigned —", "— не назначено —" },
		{ "Drag to rotate · preview", "Тяните мышью — поворот · превью" },
		{ "Import .obj → voxel", "Импорт .obj → воксели" },
		{ "File", "Файл" },
		{ "Resolution (voxels)", "Разрешение" },
		{ "Palette colors", "Палитра" },
		{ "Fill interior", "Заполнение" },
		{ "Flip Y axis", "Инверсия Y" },
		{ "Swap Y ↔ Z axes", "Обмен Y ↔ Z" },
		{ "Center in block", "Центр в блоке" },
		{ "View angle", "Угол обзора" },
		{ "Reset angle", "Сброс угла" },
		{ "Drag inside the preview → rotate camera.", "Перетащите курсор внутри превью → камера повернётся." },
		{ "Drag inside the preview to rotate.", "Тяните мышью внутри превью — поворот." },
		{ "Drag: rotate · Wheel: zoom · Right drag: pan · Middle click: reset", "ЛКМ: поворот · Колесо: зум · ПКМ: сдвиг · СКМ: сброс" },
		{ "Voxelize · Save", "Вокселизировать · Сохранить" },
		{ "Import mesh → voxel", "Импорт меша → воксели" },
		{ "Import Mesh", "Импорт меша" },
		{ "No .obj/.stl/.ply/.gltf/.glb files found in autochisel/mesh_imports/.", "В папке autochisel/mesh_imports/ не найдено файлов .obj/.stl/.ply/.gltf/.glb." },
		{ "Drop .obj/.stl/.ply/.gltf/.glb into autochisel/mesh_imports/ (.obj also takes .mtl + textures). Colors come from OBJ/glTF materials & textures (any format SkiaSharp decodes) or PLY/glTF per-vertex colors, sampled and quantized to the palette via median-cut. STL is colorless (gray).", "Положите .obj/.stl/.ply/.gltf/.glb в autochisel/mesh_imports/ (.obj также принимает .mtl + текстуры). Цвета берутся из материалов и текстур OBJ/glTF (любой формат, который декодирует SkiaSharp) либо из повершинных цветов PLY/glTF, сэмплируются и квантуются в палитру через median-cut. STL без цвета (серый)." },
		{ "Generate · Save", "Сгенерировать · Сохранить" },
		{ "Generate · Save · Load", "Сгенерировать · Сохранить · Загрузить" },
		{ "Your own generator", "Свой генератор" },
		{ "No script? Generate one with AI", "Нет скрипта? Сгенерируй через ИИ" },
		{ "No coding needed — let an AI write the generator for you:\n1. Click \"Open scripts folder\" and attach README.txt to a chat with Claude, ChatGPT or Gemini.\n2. Click \"Copy AI prompt\", paste it into the chat, and describe the shape you want.\n3. Save the .cs file the AI returns into the scripts folder — it shows up here next time you open this window.", "Кодить не нужно — пусть генератор напишет ИИ:\n1. Нажмите «Открыть папку scripts» и приложите README.txt к чату с Claude, ChatGPT или Gemini.\n2. Нажмите «Скопировать запрос для ИИ», вставьте его в чат и опишите нужную фигуру.\n3. Сохраните полученный .cs в папку scripts — он появится здесь при следующем открытии этого окна." },
		{ "Open scripts folder", "Открыть папку scripts" },
		{ "Copy AI prompt", "Скопировать запрос для ИИ" },
		{ "Copied!", "Скопировано!" },
		{ GeneratorPromptEn, "Я использую мод «Auto Chisel 2» для Vintage Story, и мне нужен генератор фигур. Я приложил файл README.txt — в нём описаны интерфейс IShapeGenerator, ShapeParameter, GeneratedShape, система координат (X=ширина, Y=вверх, Z=глубина) и рабочие примеры. Строго следуй ему.\n\nТребования:\n1. Верни ОДИН самодостаточный .cs файл с классом, реализующим IShapeGenerator. Только `using AutomaticChiselling;` и стандартные библиотеки .NET, без NuGet-пакетов и API игры.\n2. Генератор должен быть сразу на английском и русском (раздел TRANSLATION в README): DisplayName, Description, Label, Placeholder и DropdownLabels оформи через Lang.L(\"английский\", \"русский\").\n3. Name, Id параметров и DropdownValues оставь на английском и без перевода — по ним сохраняется прогресс, а Generate() сравнивает именно их.\n4. Задай разумные Default/Min/Max для каждого параметра. Для крупных фигур вызывай GeneratorTools.CheckVoxelBudget(count).\n5. Generate() работает в фоновом потоке: не обращайся из него к игре. Любое значение от Min до Max должно работать; исключение бросай только с понятным текстом, что изменить.\n6. Вспомогательные классы и enum помещай внутрь класса генератора.\n7. Если я прошу дом или другое здание, сначала попроси меня прислать один из готовых генераторов, которые для этого названы в README, и возьми его за образец.\n8. Пришли полный файл целиком, а после него — короткий список параметров.\n\nГенератор должен делать следующее: [ОПИШИ ЗДЕСЬ НУЖНУЮ ФИГУРУ]." },
		{ "Pixel Art", "Пиксель-арт" },
		{ "Pixel art image", "Картинка (пиксель-арт)" },
		{ "Drop a PNG / JPG / BMP / GIF / WebP into autochisel/images/, pick it below, set thickness / backing / alignment, then Generate. Pixels are quantised to the chosen number of colours; transparent pixels become empty space. Use the color-pick buttons to auto-match the palette to in-game blocks before saving.", "Положите PNG / JPG / BMP / GIF / WebP в autochisel/images/, выберите файл ниже, задайте толщину / подложку / выравнивание и нажмите «Сгенерировать». Пиксели квантуются в выбранное число цветов; прозрачные пиксели становятся пустотой. Кнопки подбора цвета авто-сопоставят палитру с игровыми блоками перед сохранением." },
		{ "Image", "Картинка" },
		{ "Max size", "Макс. размер" },
		{ "Max colors", "Макс. цветов" },
		{ "Alpha cutoff", "Альфа-порог" },
		{ "Thickness", "Толщина" },
		{ "Backing", "Подложка" },
		{ "Alignment", "Выравнивание" },
		{ "Front", "Спереди" },
		{ "Center", "По центру" },
		{ "Back", "Сзади" },
		{ "(no images — drop one into autochisel/images/)", "(нет картинок — положите файл в autochisel/images/)" },
		{ "Copy world → voxel", "Копировать из мира → воксели" },
		{ "Filename", "Имя файла" },
		{ "Start copy mode", "Начать копирование" },
		{ "(type here)", "(ввести)" },
		{ "Filename (without extension)", "Имя файла (без расширения)" },
		{ "Select two world corners with an empty hand: 1st RMB = first corner, 2nd RMB = second corner, then RMB moves them in turn; LMB moves the first one. The − and + buttons on the top bar move the sides, Save writes the model to autochisel/models/. Chisel blocks are copied as they are; stairs, slabs, plants and other non-cube blocks become empty space.", "Выберите два угла области пустой рукой: 1-я ПКМ — первый угол, 2-я ПКМ — второй, дальше ПКМ двигает их по очереди; ЛКМ двигает первый. Кнопки − и + на верхней панели двигают стороны, «Сохранить» записывает модель в autochisel/models/. Чизель-блоки копируются как есть; лестницы, плиты, растения и другие не кубические блоки становятся пустотой." },
		{ "Regular blocks", "Обычные блоки" },
		{ "ON: regular blocks the chisel accepts (stone, planks, logs…) are copied as full chisel blocks of their material, as if already chiseled. Blocks that cannot be chiseled (crates, coal piles, chests…) and lamps become empty space; creative light blocks are copied. Each regular block is 4096 voxels, so large selections take time and memory.", "ВКЛ: обычные блоки, которые принимает резец (камень, доски, брёвна…), копируются как целые чизель-блоки своего материала, будто уже зачизелены. Блоки, которые чизлить нельзя (ящики, кучи угля, сундуки…), и лампы становятся пустотой; творческие светильники копируются. Каждый обычный блок — 4096 вокселей, поэтому большие выделения требуют времени и памяти." },
		{ "OFF: only chisel blocks are copied; regular blocks become empty space.", "ВЫКЛ: копируются только чизель-блоки; обычные блоки становятся пустотой." },
		{ "No chisel blocks in selection.", "В выделении нет чизель-блоков." },
		{ "No chisel or full blocks in selection.", "В выделении нет ни чизель-блоков, ни целых блоков." },		{ "Closes this window and arms the in-world selector. A floating bar will appear on top.", "Закроет это окно и активирует выбор в мире. Сверху появится плавающая панель." },
		{ "OBJ parse failed: ", "Не удалось распарсить OBJ: " },
		{ "Mesh parse failed: ", "Не удалось распарсить меш: " },
		{ "Voxelization failed.", "Вокселизация не удалась." },
		{ "mesh", "сетка" },
		{ "no selection yet", "выделение не задано" },
		{ "{0} block(s) selected", "выделено блоков: {0}" },
		{ "3D preview: ON", "3D-превью: ВКЛ" },
		{ "3D preview: OFF", "3D-превью: ВЫКЛ" },
		{ "3D preview disabled", "3D-превью выключено" },
		{ "Turn off for very large models — saves memory and time, the model still gets built.", "Выключите для очень больших моделей — экономит память и время, модель всё равно соберётся." },
		{ "Max voxels", "Макс. вокселей" },
		{ "Careful: if you don't have enough memory, the game will crash.", "Осторожно: если у вас не хватит памяти, игра крашнется." }
	};

	private static Language GetCurrent()
	{
		try
		{
			return ModSettings.Instance.Language;
		}
		catch
		{
			return Language.English;
		}
	}

	/// <summary>True when the mod UI is set to Russian.</summary>
	public static bool IsRussian => GetCurrent() == Language.Russian;

	/// <summary>
	/// Picks the text for the current UI language. Meant for generator scripts:
	/// <c>Label = Lang.L("Height", "Высота")</c>.
	/// </summary>
	public static string L(string english, string russian)
	{
		return (IsRussian && !string.IsNullOrEmpty(russian)) ? russian : english;
	}

	/// <summary>Same as <see cref="L(string, string)"/> for whole arrays (dropdown labels).</summary>
	public static string[] L(string[] english, string[] russian)
	{
		return (IsRussian && russian != null && english != null && russian.Length == english.Length) ? russian : english;
	}

	/// <summary>
	/// Text that is formatted when it is shown, so a status built earlier (e.g. on a worker thread)
	/// follows a later language switch. Captures only <paramref name="args"/>.
	/// </summary>
	public static Func<string> Live(string english, string russian, params object[] args)
	{
		return () => args.Length == 0 ? L(english, russian) : string.Format(L(english, russian), args);
	}

	/// <summary><see cref="Live"/> for a <see cref="T"/> key.</summary>
	public static Func<string> LiveT(string english, string suffix = "")
	{
		return () => T(english) + suffix;
	}

	/// <summary>Joins live texts; null parts are skipped.</summary>
	public static Func<string> Concat(params Func<string>[] parts)
	{
		return () => string.Concat(parts.Select(p => p?.Invoke() ?? ""));
	}

	public static string T(string english)
	{
		if (string.IsNullOrEmpty(english))
		{
			return english;
		}
		if (GetCurrent() == Language.Russian && RU.TryGetValue(english, out var value))
		{
			return value;
		}
		return english;
	}
}
