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

## Сейчас
- Ждём, пока Unity (открыт, сцена HeistLevel_Test) перекомпилирует скрипты и выполнит `GorillaV4RunOnce` → Swap.
  Результат: `Logs/GorillaV4Swap.txt`. Если там `ERROR: ... несохранённые изменения` — сохранить сцену и запустить меню вручную.
- **Блокер (21:10):** Unity перекомпилирует только при фокусе окна. Последняя его компиляция поймала промежуточную версию
  `VRHandPoseController.cs` (ещё без `using System.Collections.Generic`) — в консоли Unity сейчас ошибка `List<>`.
  Текущий файл исправен (ручная компиляция: 0 ошибок). Нужно просто **кликнуть в окно Unity** — он пересоберёт скрипты,
  ошибка уйдёт, и `GorillaV4RunOnce` сам выполнит замену. Программно вывести Unity на передний план Windows не дала.

## Осталось (по TASK_gorilla_v4_replace.md)
1. [ ] Применить замену (`Tools/Heist/Player/Swap To Gorilla V4`): VRGorillaPlayer, NetworkGorillaAvatar, ПК-гориллы
   в MainHub и HeistLevel_Test, маска (FaceMaskBuilder). Проверить `Logs/GorillaV4Swap.txt`, закоммитить префабы/сцены
   и новые `.meta` (`Assets/Art/GeneratedModels/Gorilla_V4.meta`, метки скриптов).
2. [ ] Посмотреть снимки `HubPreview/GorillaV4_*.png` (спереди, сбоку, зеркало, лицо, взгляд, рот, моргание, кулак,
   указка, цвета, корона+маска, цепь); поправить посадку косметики/маски, если нужно.
3. [ ] `Tools/Heist/Player/Gorilla V4 Play Check`: консоль без ошибок, ПК-режим и VR-руки (F1) в обеих сценах,
   снимок в зеркале хаба, хват лута с обхватом.
4. [ ] Показать скриншоты пользователю + короткий список: что сделано, что не вышло, что проверить в шлеме.
5. [ ] Мерж в `main` — только после «да». `Gorilla_Final` не удалять.

## Проблемы и заметки
- Пропорции V4 ≠ Gorilla_Final: длина руки та же (0.55 м), голова меньше (~0.3 м против ~0.5 м), торс короче.
- Кисти тёмно-серые (как в тексте задания); на референсе-картинке они фиолетовые. Цвет — `hand_col` в build_gorilla_v4.py.
- Не наши неотслеживаемые файлы, не коммитить: `Assets/_Recovery*` (восстановление Unity), `Claude outputs/`,
  `Assets/Scripts/Bank/Editor/BankDiagnostics.cs.meta` (из прошлой задачи про банк).
- Контрольные рендеры модели делались своим numpy-растеризатором (скрипты во временной папке, в репо не нужны).
