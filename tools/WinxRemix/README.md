# WinxRemix

Экспериментальный адаптер PC-игры Winx Club к RTX Remix. Здесь находятся наш платформенный код, launchers, анализаторы и патчи внешнего bridge/renderer. Игровая логика по-прежнему берётся из общих `Sparkplug/` и `Winx/`.

Основная проверка — оригинальная игра: изображение, управление, переходы,
жизненный цикл ресурсов и производительность. Стенды помогают локализовать
конкретную ошибку; результат исправления затем проверяется в игре.

[Каталог PC-шейдеров](../../docs/reference/shaders.md) и
[восстановленные HLSL](../../Sparkplug/Shaders/README.md) находятся в общем
дереве движка. Они описывают исходные вычисления; наличие стадии в каталоге
отдельно от поддержки её материала и draw-пути адаптером Remix.

## Структура

| Папка | Содержимое |
| --- | --- |
| `src/` | Рабочий C++ адаптер по подсистемам: runtime, native, scene, lighting, materials, skin, surface, textures и shaders |
| `tests/` | Проверки и их runners по тем же подсистемам; `patches/` внутри неё содержит стенды внешних компонентов |
| `patches/` | Изменения bridge/renderer, manifests и описание каждого комплекта |
| `scripts/` | Сборка вспомогательных программ, зависимости, диагностика, shaders и обслуживание runtime |
| `config/` | Исходные конфигурации и surface-role mod |
| `docs/`, `third-party/` | Руководство, устройство и сведения о зависимостях |

В корне оставлены README, `dependencies.json` и основные команды
`Prepare-Dependencies.ps1`, `Build-Probe.ps1`, `Run-WinxRemix.ps1`,
`Start-Probe.ps1`. Результаты запусков и сборок сохраняются в существующие
игнорируемые каталоги за пределами исходников.

Для явно выбранного набора DLL, исходников, конфигураций и toolchain есть
[проверка runtime cohort](docs/runtime-cohort.md). Она сверяет bytes и связи
manifests перед запуском; совместимость работающей игры проверяется отдельно.

[Контракт рендеринга](docs/rendering-contract.md) сопоставляет вход Remix с
нативными данными игры и текущими пробелами, задаёт границы модулей и разделяет
идентичность ресурса для Toolkit с временем жизни экземпляра. Выделены
`RemixApiSession`, `RemixResourceRegistry`, `SceneLightSnapshotSource`,
`SceneGeometrySnapshotSource`, `LightPayloadSource`, `LightWorldObserver` и
`FrameScheduler`. `RigidGeometryPacketBuilder` отделяет собственные треугольники,
материальные коэффициенты и числовое происхождение от native/COM/API ссылок
в общем пути independent/selected submit. Пакет также владеет поддержанной material
recipe, копией equations/instance/bootstrap и числовыми поколениями/описанием текстуры.
Перед чтением mip и отправкой адаптер заново проверяет ресурс.
`TextureMipSnapshotSource` владеет копией пикселей для нового hash/DDS;
адаптер удерживает текстуру во время чтения и повторно проверяет её после Release.
Общий scene snapshot, native instance lifetime и право отправки остаются отдельными.
`ResourceIdentitySource` задаёт собственные content IDs и стабильный API key
для ordinary independent/selected и legacy FFP rigid geometry. Отдельный
[renderer patch](patches/renderer-resource-identity/README.md) связывает явные API asset ID
с capture и поиском замен для одной rigid Opaque поверхности; настройка выключена
по умолчанию. Контролируемый однокадровый GPU capture без текстур и стабильность
ID после смены порядка создания ресурсов проверены на production renderer.
Полный цикл Toolkit и исходной игры требует отдельной проверки.
Для контролируемого захвата проверены создание и открытие проекта в Toolkit
и сохранение replacement-слоя. Через настоящий MCP Toolkit выполнены импорт DDS,
замена текстурного входа материала и сохранение mod; отдельный процесс USD SDK
подтвердил запись и разрешение текстуры с диска. Сохранение, закрытие и повторное
открытие изменённого контролируемого проекта через Toolkit подтверждены
с чтением texture override с диска. Применение mod в том же runtime и полный
цикл захвата оригинальной игры ещё не подтверждены.
`MaterialRecipeSource` отдельно копирует поддержанную native recipe и применяет
общие восстановленные PC mappings. Выбор уравнений и проверка фактической
привязки текстуры остаются в PC-адаптере, включая принудительную NULL-ветвь.
`SceneGeometrySnapshotSource` владеет снимком загруженной
support membership и её происхождения без camera/active selection; выбор
допустимых экземпляров и свежесть их world/resource данных остаются отдельными
задачами адаптеров. `LightPayloadSource` отделяет
вычисленный candidate от побитового совпадения с native cache; свежесть
producer этим совпадением не доказывается. Независимый API-путь готовит камеру
и поддержанный текущий пакет прямого света до экземпляров, без ожидания
исходного draw. Полнота обновления всех producer вне камеры, остальные узлы сцены и renderer-контракт
capture/replacement остаются открытыми. `LightWorldObserver` пассивно сохраняет
байты до/после исходного light world вызова и связывает их с завершёнными
Root/Manager; свежесть RT и lifetime объектов этим не доказываются.
Для наблюдавшихся обычных point lights за исходной основной камерой подтверждён
вызов оригинального world entry и совпадение их записей в полном реестре с post-call байтами
в текущем завершённом batch. В этой ветви используем данные игры без
восстановления дублирующего producer. Видимый receiver, область влияния света,
все сцены и итоговое освещение Remix этим не подтверждены.
Опциональный `-LightWorldObserver` описан в [руководстве](docs/guide.md).
`-GeometrySnapshotObserver` отдельно наблюдает исходную selection, загруженную
membership и доступные world/mesh inputs перед расширением selection.
Завершённый scope и совпадение данных не квалифицируют lifetime, материал,
draw eligibility или визуальный результат. Его обычный запуск через
Original/system также описан в [руководстве](docs/guide.md).
Проверки классов и интеграции описаны
в [устройстве адаптера](docs/development.md); игровой/GPU-зачёт ими не заменяется.

## Запуск подготовленной установки

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/Run-WinxRemix.ps1 -Mode RTX
```

Режимы `RTX`, `Raster` и `Original` выбирают трассировку Remix, его raster-путь и исходный D3D9. Launcher использует выбранную локальную копию игры и установленный прототип; сборка проверочной DLL сама по себе не подготавливает полный runtime. Одновременные запуски ограничивает скрипт.

## Зависимости и сборка

Версии внешних компонентов заданы в [dependencies.json](dependencies.json). Исходники Remix и игровые файлы хранятся локально, в Git входят только наши компоненты и патчи.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/Prepare-Dependencies.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/Build-Probe.ps1 -OutputDirectory artifacts/WinxRemix/build-check
```

Нужны Python 3, Git, MSVC C++ и Windows SDK. Подготовка получает недостающие внешние исходники; последующая сборка проверяет закреплённые зависимости.

Для SDK RTX Remix 1.6.1 укажите `-RemixVersion 1.6.1` в обеих командах.
Этот профиль использует [отдельный lock](dependencies-1.6.1.json), копию C SDK
0.6.5 и generated includes в `local-data/rtx-remix/dependencies-1.6.1/include`.
По умолчанию подготовка получает закреплённую ревизию в
`local-data/rtx-remix/upstream/dxvk-remix-1.6.1`. Для уже скачанного checkout
передайте его путь через `-RemixSourceDirectory` в обе команды.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/Prepare-Dependencies.ps1 -RemixVersion 1.6.1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/Build-Probe.ps1 -RemixVersion 1.6.1 -OutputDirectory artifacts/WinxRemix/build-check-1.6.1
```

Манифест сборки 1.6.1 записывает SDK, ревизию, lock и generated metadata,
а также связывает журнал компилятора с данными MSVC, записанными перед сборкой.
Команды готовят только зависимости и DLL адаптера. Для запуска нужен отдельный
совместимый комплект клиента, сервера и renderer.

## Границы прототипа

`-AutoSurfaceRoles` включает экспериментальную передачу совпадающих проходов через Remix API. **USD capture в этом режиме пока отключён от рабочего сценария: известен access violation в x64 Remix.** Скриншоты и диагностика адаптера имеют отдельный путь. Полная совместимость сцен, освещения и skin ещё не заявлена.

Причина ошибки экспорта материалов API и критерии проверки описаны в
[заметке о USD-захвате](docs/usd-capture.md).

[Профили запуска, параметры и ограничения](docs/guide.md) · [Устройство адаптера](docs/development.md) · [Внешние компоненты](third-party/README.md).

[Пакеты Skin](docs/skin-packets.md) описывают общий входной контракт,
подготовку готовой геометрии с исходными весами, захват материалов и текстур,
компактный API backend, получение текущего пакета без sampled журнала,
подготовку ColorMode4 draw state и границу между наблюдением и игровым submit.
[GPU-стенд](patches/renderer-skinning-fix/README.md#сравнение-сохранённых-пакетов)
сравнивает сохранённые пакеты с настоящим вычислительным ядром Remix.

[Завершение процессов](docs/process-lifetime.md) описывает общий обработчик
ожидания и небольшой проверочный стенд без игры и GPU.
