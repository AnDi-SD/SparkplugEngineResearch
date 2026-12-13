# Устройство SmoExporter

GUI / CLI → SmoExporter.Core → общая сцена → writer выбранного формата.

| Каталог | Ответственность |
| --- | --- |
| [SmoExporter.Core](../SmoExporter.Core/) | Выбор сцены, координаты и экспорт |
| [SmoExporter.Gui](../SmoExporter.Gui/) | WPF-интерфейс |
| [SmoExporter.Cli](../SmoExporter.Cli/) | Командная строка |
| [SmoExporter.FormatTests](../SmoExporter.FormatTests/) | Проверки записанного результата |

Общие исходники, native ABI и границы managed-слоя описаны в [общем ядре](../../shared-core.md). Алгоритмы форматного чтения и игрового поведения не копируются в интерфейс этого инструмента.

`TextureColorBaker` работает с UV, индексами треугольников, цветами RGBA и декодированными пикселями BGRA. Его результат содержит пиксели и выходные UV. При построении атласа он также возвращает соответствие углов исходным вершинам. `SmoBakedTextures` переносит по нему остальные атрибуты меша, кодирует изображения и передаёт их писателям в общей сцене. `SmoExportFiles` проверяет совместимость выходных форматов и возвращает результат записи каждого запрошенного файла в GUI и CLI.

`SmoExporter.Core/Pmx` формирует модель PMX 2.0 из общей сцены. `PmxRig` использует inverse bind из skin и преобразует веса в BDEF. `PmxModel` собирает размещения и материалы, а `PmxBinaryWriter` записывает секции и имена в UTF-16LE. PMX вызывает общий модуль запекания для своего результата. Проверки двоичного формата запускаются аргументом `--pmx-format <каталог>` в `SmoExporter.FormatTests`. [Спецификация PMX](https://github.com/dskjal/OpenMMD/blob/main/docs/specification/pmx2.1-specification.md).

[Сборка и правила](../../../CONTRIBUTING.md) · [Руководство](../README.md).
