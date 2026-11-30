# PROGRESS — замена модели игрока на Gorilla_V4

Задание: `design/refs/gorilla_v2/TASK_gorilla_v4_replace.md`.
Ветка: **`feature/gorilla-v4`**. В `main` не мержить и не пушить без «да» пользователя.
Обновлено: 2026-11-29.

## Как продолжить («продолжай дело»)
1. Прочитать этот файл, `TASK_gorilla_v4_replace.md` и `git log --oneline main..feature/gorilla-v4`.
2. Проверить ветку: `git branch --show-current` → `feature/gorilla-v4`.
3. Начать с первого пункта «Осталось» ниже. Сделанное не переделывать.

## Инструменты
- **Blender 5.2.5 LTS (портативный)**: `C:\Users\goykh\Tools\Blender\blender-5.2.5-windows-x64\blender.exe`
  (скачан с download.blender.org, SHA256 сверен; удалить — стереть папку).
- Пересборка модели (меш, риг, веса, текстура → `Gorilla_V4.fbx`, `Textures/*.png`):
  ```
  & "$env:USERPROFILE\Tools\Blender\blender-5.2.5-windows-x64\blender.exe" -b --factory-startup -P Assets\Art\GeneratedModels\Gorilla_V4\Source\build_gorilla_v4.py
  ```
  Необязательно: `$env:GV4_NPZ = <папка>` — сохраняет позы в .npz для контрольных рендеров.
- Unity-меню (после компиляции скриптов):
  - `Tools/Heist/Player/Swap To Gorilla V4` (`Assets/Editor/Player/GorillaV4Swap.cs`) — подключить V4 везде + маска + снимки;
  - `Tools/Heist/Player/Gorilla V4 Preview` — только снимки `HubPreview/GorillaV4_*.png`;
  - `Tools/Heist/Player/Gorilla V4 Play Check` (`GorillaV4PlayCheck.cs`) — Play Mode в MainHub и HeistLevel_Test
    (ПК-режим, зеркало хаба, VR-руки как F1, кулак, хват лута) → `Logs/GorillaV4PlayCheck.txt`, `HubPreview/GorillaV4_play_*.png`.
- Если Unity открыт, batchmode недоступен (проект занят). Тогда инструменты запускаются в редакторе:
  одноразовый `Assets/Editor/Player/GorillaV4RunOnce.cs` после перекомпиляции запускает Swap,
  пишет отчёт в `Logs/GorillaV4Swap.txt` и удаляет себя. Unity перекомпилирует, только когда его окно в фокусе.

## Сделано
- [x] **Шаг 0** (`811937d`): исходник Tripo перенесён в `Assets/Art/GeneratedModels/Gorilla_V4/Source/Gorilla_V4_Tripo.glb`;
  `TripoAssetPostprocessor` не трогает папку `Gorilla_V4/` (атлас 1024, тинт без сжатия).
- [x] **Шаг 1 — меш и риг** (`003eded`, скрипт `Gorilla_V4/Source/build_gorilla_v4.py`):
  - меш сшит, глаза упрощены (3700 → 170 граней) и висят на костях `Left_Eye`/`Right_Eye` (центр сферы глаза);
  - **рот**: разрез по дну борозды губ (цепочка рёбер), тёмная полость и язык, кость `Jaw`;
  - **кисти**: 4 тонких пальца срезаны по запястью → тёмно-серая кисть: большой + 2 толстых пальца, по 3 фаланги (+DistalEnd);
  - **скелет** в именах Gorilla_Final: Hips → Spine → Chest → Neck → Head, Jaw, Left_Eye/Right_Eye, Breath (дыхание),
    Left/Right_Shoulder → UpperArm → LowerArm → Hand, Thumb/Index/Middle × Proximal/Intermediate/Distal/DistalEnd;
  - веса: тело — тепловые (Blender), лицо/челюсть, кисти, глаза — по формулам; проверены позой (руки, кулак, рот, моргание);
  - **текстура** 1024: исходный атлас 512 без пересэмплинга + плашки кистей и рта; шерсть в RGB серая (яркость),
    в альфе маска шерсти; под глазами нарисовано закрытое веко (видно при моргании);
  - меш поделён на `Body` и `Head` (голова → слой LocalHead); ~5200 треугольников, 1 материал.
- [x] **Шаг 2 — код анимации** (`27b3c67`), всё включается только для V4, Gorilla_Final работает по-старому:
  - `GorillaFinalRig`: нейтральный хват из позы привязки (`neutralFromBind`, `thumbBase`/`fingerBase`),
    шея (`neckBone`, `neckShare`) и плавный доворот торса (`smoothBodyYaw`);
  - `VRHandPoseController`: пальцы обхватывают предмет в руке (`VRGrabber.Held` / лут у ладони чужой гориллы);
  - `GorillaEyeGaze`: `rotateEyeBones` — поворот костей глаз; смотрит на предмет в руке / ближайшего игрока, иначе вперёд;
  - `GorillaFaceEmotes`: моргание (2–6 с) и эмоции — сплющивание глаза (`EyeParts.eyeBone`);
  - `GorillaVoiceMouth`: рот по голосу — кость `jaw`;
  - `GorillaBreathing` (новый): дыхание грудью (кость Breath);
  - `PlayerSkinController`: `useDetailTint` — шерсть красится detail-картой URP Lit по маске (один материал);
  - `FaceMaskBuilder`: разметка лица V4 по костям глаз (маска грабителя под новое лицо);
  - `GorillaV4Swap` (меню Swap To Gorilla V4): замена модели в VR-, сетевом и ПК-аватарах, перенос косметики,
    ссылок, `Mouth_Voice`, `KeyTipTrigger`, настройка всех компонентов, пересборка маски, снимки.
- [x] Компиляция (Roslyn из Unity, ручная проверка): Assembly-CSharp и Assembly-CSharp-Editor — 0 ошибок, 0 предупреждений.

- [x] **Шаг 3 — замена применена** (`4dcecee`, 2026-11-30): VRGorillaPlayer, NetworkGorillaAvatar, ПК-гориллы
  в MainHub и HeistLevel_Test — модель V4 (масштаб 1.115), хват рук VR-игрока подключён к пальцам, косметика пересажена;
  маска грабителя пересобрана под лицо V4 (зазор с короной 1.8 см), образцы на витрине; материал `M_Gorilla_V4`.
- [x] Исправлено (`3a57859`, `8b8b5ff`, `fdc6097`): светлые швы и кайма на краях лица/груди (поля островов,
  почти бинарная маска, тень шерсти у кожи), масштаб снимков-превью, глаза (запечены в свою плашку, без фиолетовых
  крапинок). Снимки `HubPreview/GorillaV4_*.png` и `production/qa/evidence/gorilla_v4_*.png` — актуальные.

- [x] **Шаг 4 — проверка в Play Mode** (`Tools/Heist/Player/Gorilla V4 Play Check`, 2026-11-30): RESULT OK.
  MainHub и HeistLevel_Test, ПК-режим и VR-руки (как F1): V4, 3 пальца, челюсть, кости глаз, моргание, дыхание —
  работают; глаза модели в 3 см за камерой; **0 ошибок в консоли** в обеих сценах; в Банке рука берёт ключ-карту,
  пальцы останавливаются на ней (обхват). Снимки `HubPreview/GorillaV4_play_*.png` (зеркало хаба, ПК, VR, кулаки, хват).
- [x] Косметика (`a0504fd`, `8a32cc2`): корона обхватывает голову над маской (зазор 0.7 см), цепь — у основания шеи.

- [x] (`71f0b0c`, 2026-11-30) Рот: адаптивный порог шума в `GorillaVoiceMouth` (фон микрофона больше не держит рот
  открытым). `CampfireFlicker`: исправлен NullReferenceException в консоли хаба. Добавлена
  `Tools/Heist/Player/Gorilla V4 Diagnostics` (`GorillaV4Diag.cs`) — в Unity ещё НЕ запускалась.

## Сейчас — замечания пользователя после теста (2026-11-30), не закрыты
Пользователь: «рот кривит и постоянно открытый, выражение лица не то, руки кривые; смотри в зеркало в лобби».
1. **Рот постоянно открыт** — вероятно фоновый шум микрофона (порог был фиксированный 0.006). Исправлено адаптивным
   порогом (`71f0b0c`), но не проверено в игре.
2. **Рот кривится** — при открытии уголки рта стоят, а нижняя губа и щёки тянутся (низкополигональное лицо,
   несимметричные уголки x −0.048 / +0.059). Идея: смягчить боковой спад веса челюсти (`w_lat` в build_gorilla_v4.py),
   уголкам дать ~0.3–0.4 веса, уменьшить `jawOpenAngle` 16° → ~11°.
3. **Выражение лица не то** — не диагностировано. Проверить: взгляд (`GorillaEyeGaze`, maxYaw 16/maxPitch 10), моргание
   (`GorillaFaceEmotes`, ось сплющивания), «натуга»/«испуг»; снимок лица в покое — `Gorilla V4 Diagnostics`.
4. **Руки кривые** — не диагностировано. Идея: IK локтя с сохранением оси сгиба из позы привязки (сейчас
   `FromToRotation` в `GorillaFinalRig.Solve` не держит скрутку плеча — у A-позы V4 это может ломать локоть), проверить
   поворот кисти (`rotationOffset`).
Следующий шаг: запустить `Tools/Heist/Player/Gorilla V4 Diagnostics` (Unity не в Play Mode, окно в фокусе) и смотреть
`HubPreview/GorillaV4_diag_*.png` + `Logs/GorillaV4Diag.txt` (позы рук, лицо в покое, зеркало лобби, уровень микрофона).
- Окно Unity можно активировать из консоли: `(New-Object -ComObject WScript.Shell).AppActivate(<PID Unity>)` —
  после этого он перекомпилирует скрипты и выполнит одноразовый скрипт (SetForegroundWindow Windows не даёт).

## Осталось (по TASK_gorilla_v4_replace.md)
1. [x] Применить замену (см. шаг 3).
2. [x] Снимки `HubPreview/GorillaV4_*.png` просмотрены: спереди, сбоку, лицо, взгляд, рот, моргание, кулак, цвета,
   корона+маска, цепь.
3. [x] Play Check (см. шаг 4).
4. [x] Скриншоты и итоговый список показаны пользователю.
5. [ ] Мерж в `main` — только после «да». `Gorilla_Final` не удалять.
6. [ ] Проверить в шлеме (см. «Проверить руками» ниже) и подправить по ощущениям.

## Проверить руками в шлеме
- Поворот кисти относительно контроллера (`GorillaFinalRig.left.rotationOffset` = (0,0,-90), как у Gorilla_Final;
  правая — зеркало левой). Можно крутить в Play Mode.
- Длина рук и посадка тела под камерой (масштаб 1.115 по длине руки 0.55 м; торс короче, чем у Gorilla_Final).
- Доворот торса за головой (`smoothBodyYaw`, `bodyYawSpeed` 4, `maxNeckYaw` 50) — не укачивает ли.
- Рот по голосу двух клиентов (свой — в зеркале, чужой — по его голосу); моргание и взгляд на собеседника.
- Пальцы при хвате разного лута (кулак/обхват), «указка» на клавишах GRABZ OS.

## Проблемы и заметки
- Пропорции V4 ≠ Gorilla_Final: длина руки та же (0.55 м), голова меньше (~0.3 м против ~0.5 м), торс короче.
- Кисти тёмно-серые (как в тексте задания); на референсе-картинке они фиолетовые. Цвет — `hand_col` в build_gorilla_v4.py.
- Не наши неотслеживаемые файлы, не коммитить: `Assets/_Recovery*` (восстановление Unity), `Claude outputs/`,
  `Assets/Scripts/Bank/Editor/BankDiagnostics.cs.meta` (из прошлой задачи про банк).
- Контрольные рендеры модели делались своим numpy-растеризатором (скрипты во временной папке, в репо не нужны).
