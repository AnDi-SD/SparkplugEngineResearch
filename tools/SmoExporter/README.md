# SmoExporter

Экспорт PC-ресурсов Sparkplug в GLB, FBX, OBJ и PMX с сохранением исходного SMO. Рабочее дерево — **0.7.0**, опубликованная линия — **0.5.0**.

## Использование

Откройте или перетащите SMO в окно, выберите формат, ресурсы и SAN-анимации, затем папку результата. Профиль **Авто / Персонаж / Уровень** определяет доступные операции. Для уровня по умолчанию экспортируется собранная сцена. Переключатель **По системе / Русский / English** запоминает язык интерфейса.

**Запечь цвета вершин** переносит поддерживаемые цвета и прозрачность в готовые текстуры. В CLI включите `--bake-vertex-colors`. После экспорта журнал показывает результат по каждому файлу, а кнопка **Открыть папку** открывает каталог результата.

```powershell
dotnet run --project tools/SmoExporter/SmoExporter.Gui
dotnet run --project tools/SmoExporter/SmoExporter.Cli -- model.smo --output exported --glb
dotnet run --project tools/SmoExporter/SmoExporter.Cli -- model.smo --fbx --animation walk.san
dotnet run --project tools/SmoExporter/SmoExporter.Cli -- model.smo --pmx --output exported
dotnet run --project tools/SmoExporter/SmoExporter.Cli -- level.smo --glb --preserve-instances
dotnet run --project tools/SmoExporter/SmoExporter.Cli -- level.smo --glb --bake-vertex-colors --bake-size 512
```

Без переключателя формата CLI записывает GLB и OBJ. `--help` показывает параметры. Команды выполняются из корня репозитория.

| Формат | Особенности |
| --- | --- |
| GLB | Геометрия, материалы, skin, поддерживаемая анимация, общие mesh-инстансы |
| FBX | Геометрия, skin и SAN через FBX SDK; нужен совместимый `SmoFbxBridge.exe` |
| OBJ | Статическая геометрия и материалы; без скелета, SAN и ссылочных mesh-инстансов |
| PMX | Модель для MikuMikuDance. Геометрия, скелет с исходными именами, веса, материалы и отдельные PNG. Вершинные цвета запекаются автоматически при экспорте текстур. |

Поддержка экспорта не гарантирует воспроизведение любого игрового шейдера. Неизвестные события SAN и другие неподдерживаемые сущности не синтезируются.

[Подробное руководство и ограничения форматов](docs/guide.md) · [Устройство](docs/development.md) · [Сборка](../../CONTRIBUTING.md) · [FBX-мост](../FbxBridge.Native/README.md).
