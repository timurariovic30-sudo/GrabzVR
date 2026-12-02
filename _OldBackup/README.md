# _OldBackup — архив старой игры (до ребута 2026-12-02)

Здесь лежит всё, что было в проекте до ребута «GoreTestScene»: Главный хаб, банк SUNSET TRUST, лазеры, лут,
сетевой кооп (Fusion/Voice/PlayFab-скрипты), GRABZ OS, старые редакторские билдеры, арт карт и модели
игрока Gorilla_Final / Gorilla_V4.

Папка лежит **рядом** с `Assets`, поэтому Unity её не видит и не компилирует. Структура путей сохранена:
`_OldBackup/Assets/...` = бывший `Assets/...`. Вместе с каждым файлом перенесён его `.meta`, поэтому GUID и все
ссылки между старыми ассетами целы.

## Как вернуть что-то обратно
Перенести файл или папку **вместе с `.meta`** на прежнее место внутри `Assets` (лучше через `git mv`), например:

```
git mv _OldBackup/Assets/Scripts/Heist/LootItem.cs      Assets/Scripts/Heist/LootItem.cs
git mv _OldBackup/Assets/Scripts/Heist/LootItem.cs.meta Assets/Scripts/Heist/LootItem.cs.meta
```

Сцены MainHub и HeistLevel_Test ссылаются на десятки скриптов и ассетов отсюда — чтобы они снова открылись целиком,
нужно вернуть всё, на что они ссылаются (проще всего — переключиться на ветку `feature/gorilla-v4` или `main`).

## Что осталось в Assets
- `Scripts/Locomotion` — GorillaLocomotion (MIT): передвижение руками;
- `Scripts/Player` — PlayerModeSwitcher (VR / симулятор), GorillaBodyFollower, GorillaStickTurn;
- `Scripts/Util/ProximityCameraEnabler` — экономное зеркало;
- `Prefabs/Player/VRGorillaPlayer.prefab` — VR-риг игрока (XR Origin, камера, контроллеры, коллайдеры);
- `Editor/Tripo/TripoAssetPostprocessor` — обработка будущих Tripo-пропсов в `Art/GeneratedModels`;
- плагины и настройки: Photon (Fusion, Voice), PlayFabSDK, XR, XRI, Samples (XR Device Simulator), TextMesh Pro, Settings, Audio;
- `Scenes/SampleScene.unity` (по CLAUDE.md — не трогать).
