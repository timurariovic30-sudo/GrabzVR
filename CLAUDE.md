# GrabzVR — правила проекта

VR-игра в стиле Gorilla Tag (Meta Quest): передвижение на руках (GorillaLocomotion) и модульная расчленёнка гориллы.
**Ребут 2026-12-02:** старая игра про ограбление (Главный хаб, банк SUNSET TRUST, лазеры, лут, сетевой кооп, GRABZ OS,
модели Gorilla_Final / Gorilla_V4) перенесена в `_OldBackup/` — см. `_OldBackup/README.md`; прежние правила проекта —
`_OldBackup/CLAUDE_old_game.md`. Папка лежит рядом с `Assets`: Unity её не видит и не компилирует.
**Unity 6000.6.10f1 + URP 17.6**, OpenXR (Quest через Link и Android), XR Interaction Toolkit 3.7 (используется XR Device Simulator).
Плагины сети установлены, но сетевых скриптов игры сейчас нет: **Photon Fusion 2.1**, **Photon Voice 2**, **PlayFab** (Title ID `1FEC73`).
Разработка идёт вдвоём с двух ПК через git. Комментарии в коде и тексты в игре на русском.

## Сцены и Build Settings
| Индекс | Сцена | Назначение |
|---|---|---|
| 0 | `Assets/Scenes/GoreTestScene.unity` | Тестовая сцена расчленёнки: пол 34×34 м, паркур (стена, ступени 0.5…2.5 м, башня 5.5 м, разрыв между платформами, стена с уступами, столбы, пандус), красный и синий кубы-триггеры, табличка с клавишами, зеркало, `VRGorillaPlayer`, XR Device Simulator |
| — | `Assets/Scenes/SampleScene.unity` | **Не трогать.** В Build Settings выключена |

## Сборка тестовой сцены: Tools/Gore
- `Tools/Gore/Build Gore Test (assets + player + scene)` (`GoreSceneBuilder`, `Assets/Editor/Gore/`) — **идемпотентный**: текстуры (из .glb и сгенерированные), материалы, меши, префабы частей и крови обновляются на месте (GUID сохраняются); в `VRGorillaPlayer.prefab` пересоздаёт только `GoreAvatar` и `GoreFX`; **сцену создаёт, только если её нет** — ручные правки в ней не затираются.
- `Tools/Gore/Rebuild GoreTestScene (overwrite)` — пересоздаёт сцену целиком (ручные правки пропадут; спрашивает).
- Билдер ничего не делает, если в редакторе есть несохранённая сцена; работает в новой пустой сцене и в конце открывает GoreTestScene. Отчёт — `Logs/GoreBuild.txt`.
- Значения, которые билдер задаёт явно (масштабы частей, размер аватара, сила выброса крови `armBurstCount`/`bodyBurstCount`, размеры капель), при повторном запуске перезаписываются — их меняют в билдере, остальное — в инспекторе.
- `Tools/Gore/Play Check (screenshots)` (`GorePlayCheck`) — автотест в Play Mode без шлема: K → нити и кровь → вторая рука (культя) → R → правая (без зеркала) → M → R → хват части. Отчёт `Logs/GorePlayCheck.txt` (состояние, трасса высот игрока, ошибки консоли, `RESULT`), снимки `production/qa/evidence/gore/*.png`.
- Запуск «снаружи» при открытом редакторе (batchmode занят): пустые файлы `Logs/GoreBuild.request` / `Logs/GorePlayCheck.request` (`GoreAutomation`, проверяет раз в 1.5 с, только вне Play Mode). Unity перекомпилирует скрипты, только когда окно редактора в фокусе.

## Модели (Tripo, `Assets/Art/Gore/Models`)
| Файл | Что это | Риг |
|---|---|---|
| `Gore_FullGorilla.glb` | целая горилла, Т-поза, 6.7k треуг. | 78 костей Tripo (`L_Upperarm`, `Head`, `NeckTwist01`, `Spine02`, `Pelvis`…) |
| `Gore_OneArmGorilla.glb` | горилла без правой руки, мясной срез на правом плече, 19k | нет (исходник) |
| `Gore_OneArmGorilla_Rigged.glb` | та же модель со скелетом целой гориллы | веса перенесены `tools/blender/gore_rig_one_arm.py` |
| `Gore_SeveredArm.glb` | оторванная **левая** рука (для правой отражается), 19.7k | нет |
| `Gore_SeveredHead.glb` | голова с длинным позвоночником, 19.8k | нет |
| `Gore_LowerTorso.glb` | нижняя часть торса (срез сверху), 19.6k | нет |
| `Gore_Extra_BloodyGorilla.glb` | окровавленная горилла с рёбрами — в задаче не упомянута, не используется | есть |

- Импорт — glTFast (`.glb` прямо в Assets), текстуры 512 px вынимаются в `Assets/Art/Gore/Textures`. `TripoAssetPostprocessor` эту папку не трогает (он только для `Art/GeneratedModels`).
- Оси в Unity (glTFast отражает X): у горилл лицо **+Z**, левая рука **−X**; у оторванной руки плечо на +X; у головы макушка +Y, лицо +X; у торса срез вверх.
- Новая однорукая модель → снова прогнать Blender-скрипт (портативный Blender 5.x: `C:\Users\goykh\Tools\Blender\…`), затем `Tools/Gore/Build Gore Test`.
- Полигонаж частей ~20k треугольников — для Quest тяжеловато: при перегенерации в Tripo — «Умная сетка», 5–8k.

## Игрок `VRGorillaPlayer` (`Assets/Prefabs/Player/VRGorillaPlayer.prefab`)
- XR Origin → `Camera Offset` → `Main Camera` (голова GorillaLocomotion, SphereCollider), `Left/Right Controller` (TrackedPoseDriver);
- `Player` (`Assets/Scripts/Locomotion`, GorillaLocomotion, MIT) — передвижение руками; локальная доработка: `leftHandEnabled` / `rightHandEnabled` + `SetHandEnabled` (оторванная рука не отталкивается);
- `BodyCollider` (капсула + `GorillaBodyFollower`), `GorillaStickTurn` (режим и скорость — поля компонента);
- `LeftHandFollower` / `RightHandFollower` — сферы-руки (триггеры, без рендера) + `GoreGrabber` (хват частей курком или грипом);
- `GoreAvatar`: `FullGorilla` и `OneArmGorilla` (модель + `GoreGorillaRig`); голова каждой модели — отдельный меш на слое `LocalHead`;
- `GorillaDismemberment` (корень) и `GoreFX` (`GoreBloodSystem`).
- `PlayerModeSwitcher` (`Assets/Scripts/Player`): шлем активен → VR; без шлема и без десктопного игрока → сразу XR Device Simulator (VR-руки с клавиатуры); в симуляторе поворот стиком выключен. Десктопного игрока (`DesktopTestPlayer`) после ребута нет — он в архиве.

## Расчленёнка (`Assets/Scripts/Gore`)
- `GorillaDismemberment.SeverArm(bool isLeft)`: FullGorilla прячется, включается OneArmGorilla (срез модели справа; для **левой** руки та же модель со **Scale X = −1**), рука выключается в GorillaLocomotion (`SetHandEnabled`) и в хвате, в позе плеча появляется физическая рука. Вторая рука: оставшаяся рука однорукой «схлопывается» в плечо, на месте — культя (`M_Gore_Stump`), игрок без рук.
- `DismemberFullBody()`: модель скрывается, разлетаются голова с позвоночником, нижний торс и оставшиеся руки; `RestorePlayer()` возвращает целое тело (части остаются лежать, не больше `maxParts`, старые удаляются).
- `GoreGorillaRig` — IK головы и рук **в осях корня модели** (позиции через `InverseTransformPoint`, повороты — произведение `localRotation`), поэтому верен при отрицательном масштабе. Глаза модели на 4 см позади камеры, торс догоняет взгляд по Y.
- `ProceduralLimbRagdoll` — без запечённого скелета: ось меша методом главных компонент, 3 сегмента руки (суставы на 45% и 80% длины) / 4 сегмента головы с позвоночником, Rigidbody + 1–3 SphereCollider + CharacterJoint с пределами, меш на SkinnedMeshRenderer с плавными весами (скиннинг считает движок); раскладка кэшируется на меш и считается заранее (`Prewarm`). Меш части должен быть Read/Write.
- Нижний торс — Rigidbody 9 кг + Convex MeshCollider. Части лежат на слое `GoreParts`, их можно брать рукой (`GoreGrabbable`) и кидать.
- `StretchingTendons` — 5–7 тёмно-красных нитей (LineRenderer, непрозрачный материал) с провисанием; рвутся при расстоянии > 0.7 м или через 0.5 с, половинки втягиваются с хлёстом.
- `GoreBloodSystem` — выброс непрозрачных Mesh-капель (Particles/Simple Lit, GPU instancing, коллизия только со слоем Default), пул из 60 пятен-квадов с Alpha Clipping (капли рядом с пятном растят его в лужу), капель из раны 6–8 с; на однорукой — подмена материала на кровавый (`M_Gore_OneArmGorilla_Bloody` → через 1.8 с `…_BloodyHeavy`: подтёки стекли ниже). Брызги и подтёки запекаются в текстуру билдером по 3D-позициям (рана, грудь), мясо среза не закрашивается.
- Тестовые кубы `GoreTestTrigger`: красный — отрыв руки, которой коснулись (телом/головой — ближайшей), синий — полный разрыв. Клавиши (`GoreDebugKeys`): **K** — левая рука, **L** — правая, **M** — разрыв, **R** — восстановить. Те же клавиши что-то делают и в XR Device Simulator (K/L — стик «свободной» руки, M — Menu, R — режим мыши).

## Слои и теги
- `Player` (8) — тело и руки игрока;
- `LocalHead` (9) — своя голова: своей камере не видна, зеркалу видна;
- `GoreParts` (13) — оторванные части: не сталкиваются с телом игрока (`Physics.IgnoreLayerCollision` в `GorillaDismemberment.Awake`), GorillaLocomotion от них не отталкивается (у него только `Default`), капли крови о них не бьются;
- `BusPortal` / `BusInterior` / `BusExterior` (10–12) остались от архивного автобуса: Render Objects `Bus 1–4` в `Mobile_Renderer` / `PC_Renderer` сейчас ничего не рисуют, их можно убрать отдельной задачей.

## Текст в игре — только 3D World Space
Любой игровой текст (табло, подсказки, ники, таблички) делать **только 3D-объектами в мире**: `TextMeshPro` (не `TextMeshProUGUI`) или World Space-объекты. **Никаких экранных Canvas (Screen Space Overlay/Camera)** и никакого UI, приклеенного к голове игрока: в шлеме экранный UI двоится и уезжает за край. Исключения — отладочный `OnGUI` у `PlayerModeSwitcher` и UI самого XR Device Simulator: оба только без шлема.

## Проверка перед коммитом
- Компиляция без ошибок и предупреждений (лог `Logs/Editor.log`).
- `Tools/Gore/Play Check (screenshots)` → `RESULT: OK`, снимки в `production/qa/evidence/gore/` просмотрены.
- Пока шлема нет, проверяем через XR Device Simulator (без шлема он включается сам).
- Не коммитить секреты. App ID Photon и Title ID PlayFab уже лежат в ассетах настроек.

---

## Студия: Claude Code Game Studios (агенты, скиллы, хуки)
Подключён шаблон [Claude Code Game Studios](https://github.com/donchitos/claude-code-game-studios) v1.3.0 (MIT, лицензия — `.claude/LICENSE-ClaudeCodeGameStudios.txt`): 49 агентов-ролей студии, 75 скиллов-процессов и 19 хуков в `.claude/`, настройки в `project.yaml`, документы в `design/`, `docs/`, `production/`. **Правила GrabzVR выше главнее** правил студии: при расхождении действуют они (сцены, билдеры, папки, 3D-текст, сеть).

### Технологии
- **Движок**: Unity 6000.6.10f1 (URP 17.6)
- **Язык**: C#
- **Контроль версий**: Git, двое разработчиков, ветки `main` + личные (`bank`)
- **Сборка**: Unity Editor / batchmode (`-executeMethod`), Quest (Android) и ПК (Link)
- **Ассеты**: код и ассеты в `Assets/`; Tripo-модели через `TripoAssetPostprocessor`

### Структура проекта
@.claude/docs/directory-structure.md

### Версия движка
<!-- ENGINE-REFERENCE-IMPORT: the line under this comment is engine-specific,
     and there is none until an engine is set. /setup-engine, the grow's record
     step and /project-settings (engine.name) write
     @docs/engine-reference/<engine>/VERSION.md here for the chosen engine. Skills
     that need the pinned version read that file on demand either way. -->


### Технические настройки
`project.yaml` в корне — основное хранилище настроек студии (движок, специалисты, именование, платформа, режимы); скиллы читают его через `resolve_config` (`.claude/docs/config-resolution.md`). `.claude/docs/technical-preferences.md` — запасной вариант, читается по требованию.

### Правила координации агентов
@.claude/docs/coordination-rules.md

### Протокол совместной работы
**Решает пользователь, агенты не действуют сами.** Порядок: **Вопрос → Варианты → Решение → Черновик → Одобрение**.
- Агенты спрашивают «Можно записать в [путь]?» перед Write/Edit (исключения: дописывание `active.md`, память агента, новый файл субагента по пути, который назвал его скилл; см. `.claude/rules/agent-memory.md`).
- Перед одобрением агенты показывают черновик или сводку; правки в нескольких файлах — одобрение на весь набор.
- Без указания пользователя — никаких коммитов.
- Пропущенный или отклонённый вопрос — не ответ: ничего не делать, переспросить обычным текстом и ждать.
- Сессия открыта не в корне репозитория? Сначала предупредить: хуки, запреты и режим «сначала спросить» грузятся, только когда Claude Code запущен здесь.

Подробности и примеры — `docs/COLLABORATIVE-DESIGN-PRINCIPLE.md`. Начало работы: `/start` (онбординг), `/setup-engine unity 6000.6` (закрепить движок), `/project-stage-detect` (разбор существующего проекта), `/next-step`.

### Стандарты кода
@.claude/docs/coding-standards.md

### Управление контекстом
`.claude/docs/context-management.md` читать по требованию. Два правила обязательны:
- **`production/session-state/active.md` — контрольная точка сессии.** Память — файл, а не переписка. После сжатия контекста, сбоя или `/clear` читать его первым.
- **Скрипты в `.claude/scripts/` дают наблюдения, а не вердикты.**
