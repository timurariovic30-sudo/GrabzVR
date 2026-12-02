# Ребут: GoreTestScene — прогресс

Задача: `TASK_gore_reboot.md`. Ветка `feature/gore-reboot` (от `feature/gorilla-v4`). Push и merge в `main` — только по «да».
При продолжении после обрыва: прочитать этот файл, задачу и `git log --oneline -15`.

## Найденные модели (лежали в корне репозитория, не в Assets)
| Исходный файл | Что это | Риг | Новое имя |
|---|---|---|---|
| `tripo_convert_76679807…glb` | целая горилла, Т-поза, 6.7k tris | есть (78 костей Tripo) | `Gore_FullGorilla.glb` |
| `tripo_convert_f3488047…glb` | горилла без правой руки, срез на плече, 19k tris | **нет** → риг переносится в Blender | `Gore_OneArmGorilla.glb` + `Gore_OneArmGorilla_Rigged.glb` |
| `tripo_convert_a786a941…glb` | оторванная рука, 19.7k tris | нет | `Gore_SeveredArm.glb` |
| `tripo_convert_8f5b089d…glb` | голова с длинным позвоночником, 19.8k tris | нет | `Gore_SeveredHead.glb` |
| `tripo_convert_a0dc043b…glb` | нижняя часть торса, 19.6k tris | нет | `Gore_LowerTorso.glb` |
| `tripo_convert_808e65c4…glb` | окровавленная горилла с рёбрами (в задаче не упомянута) | есть | `Gore_Extra_BloodyGorilla.glb` (не используется) |

## План и статус
- [x] 0. Коммит хвостов V4 в `feature/gorilla-v4`, ветка `feature/gore-reboot`.
- [x] 1a. Архив старого в `_OldBackup/` (сцены, скрипты Bank/Heist/Hub/Network, билдеры, префабы лута/сети, арт карт, Gorilla_V4).
  Оставлены: Locomotion, PlayerModeSwitcher, GorillaBodyFollower, GorillaStickTurn, ProximityCameraEnabler, TripoAssetPostprocessor,
  Photon/PlayFab/XR/TMP/Samples, Audio, SampleScene (CLAUDE.md: не трогать). Коммит 6a48b80.
- [x] 1b. Модели в `Assets/Art/Gore/Models`, риг OneArmGorilla (`tools/blender/gore_rig_one_arm.py` → `Gore_OneArmGorilla_Rigged.glb`).
  Ждут .meta от Unity (импорт glTFast) — коммитятся вместе со сборкой.
- [x] 2. Скрипты `Assets/Scripts/Gore/` (GorillaDismemberment, GoreGorillaRig, ProceduralLimbRagdoll, StretchingTendons,
  GoreBloodSystem, GoreBloodParticles, GoreGrabber, GoreGrabbable, GoreTestTrigger, GoreDebugKeys) + флаги рук в `Player.cs`. Написаны, не скомпилированы.
- [x] 3. Editor-билдер `Tools/Gore/Build Gore Test` собрал всё без ошибок (коммит e834f29): сцена, игрок, префабы, Build Settings.
  Запуск снаружи — файлы-запросы `Logs/GoreBuild.request` / `Logs/GorePlayCheck.request` (`GoreAutomation`).
- [ ] 4. Автотест `Tools/Gore/Play Check` (первый прогон 22:59 — RESULT OK, 0 ошибок консоли; всё работает), НО:
  - **баг:** после первого отрыва игрок проваливается под пол (камера ~0.05 м, капсула тела под плитой пола) — причина ищется
    трассой высот в автотесте (корень, камера, капсула, rb.vy, касания рук каждые 0.05 с вокруг отрыва);
  - кровь была мелкой (сделана крупнее: капли 2.5–7 см, пятна 12–32 см, выброс 110/200 капель) — проверить на снимках;
  - нити при первом отрыве пропадали за один долгий кадр — dt нитей ограничен, пулы крови создаются заранее.
- [x] 5. CLAUDE.md под новую структуру (старые правила — `_OldBackup/CLAUDE_old_game.md`).

## Заметки
- K/L/M/R совпадают с клавишами XR Device Simulator (L = стик «свободной» руки вправо → поворот). В режиме симулятора поворот стиком выключается.
- Unity открыт во время работы → редакторский код запускается одноразовым `[InitializeOnLoad]`-раннером (см. память `unity-open-editor-automation`).
