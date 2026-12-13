# Прямая камера через Remix bridge

Собственный транспорт камеры между x86 client и x64 server Remix. Параметры сборки и patch hashes находятся в [manifest.json](manifest.json); журнал испытаний хранится отдельно.

## NVIDIA RTX Remix 1.6.1

[camera-1.6.1-v1.patch](camera-1.6.1-v1.patch) применяется к base
`0a6cd5b1ee814ec390c358e0c9c32ece8895ddc0`. Точный набор изменённых
файлов и SHA-256 указан в [manifest-1.6.1.json](manifest-1.6.1.json).
Номер `371` в этой версии уже принадлежит `IDirect3DQuery9_GetData`.
Патч добавляет `RemixApi_SetupCamera` под номером `372`. Другие команды
сохраняют свои номера. Тесты x86 и x64 проверяют эти значения при компиляции.

Пара использует версию `remix-1.6.1-winx-camera-v1+0a6cd5b1`.
Сервер проверяет версию client перед подключением канала. Размер пакета
камеры, поля и обязательный ответ по UID совпадают с описанным ниже
контрактом 1.5.2. Пара рассчитана на штатный x64 renderer 1.6.1.
Игровая и GPU-приёмка выполняются отдельно.

Из корня репозитория с подготовленным исходным checkout 1.6.1
`local-data/rtx-remix/upstream/dxvk-remix-audit-1.6.1`:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/scripts/patches/direct-camera-bridge/Prepare-Bridge.ps1 -Release 1.6.1 -InitializeDetours
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/scripts/patches/direct-camera-bridge/Build-Bridge.ps1 -Release 1.6.1 -Platform x86
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/scripts/patches/direct-camera-bridge/Build-Bridge.ps1 -Release 1.6.1 -Platform x64
powershell -NoProfile -ExecutionPolicy Bypass -File tools/WinxRemix/tests/patches/direct-camera-bridge/Test-Camera.ps1 -Release 1.6.1
```

Сборка использует MSVC, Windows SDK, Python, локальные Meson/Ninja из
`local-data/rtx-remix/direct-camera-build-tools` и закреплённый Detours.
Оба компонента и тестовые программы лежат в отдельных x86/x64 подкаталогах
`local-data/rtx-remix/direct-camera-bridge-1.6.1-build`. Сборочный скрипт
отклоняет checkout с `gametargets.conf`. `-WorkDirectory` и
`-BuildDirectory` позволяют выбрать отдельные каталоги.

## Протокол


`camera-v1.patch` применяется к точному base
`b81a7b566b1eeb9edb4dc2b3c9d3972e0f253ad4`. Редактируемая копия находится в
`local-data/rtx-remix/direct-camera-bridge-work`. Это reference v1.5.2;
исходник installed `68edea01` в локальном shallow repository отсутствует.

В публичный interface client подключён `SetupCamera`; единственная новая
command `371` добавлена в конец enum. Все 372 существующих имени/значения
(включая специальный `Bridge_Terminate=65535`) сохранены. Она отправляется
по существующей DeviceBridge queue, без новой очереди или нового Present.

Используется настоящий общий `bridge_util::Serializable<CameraInfo,true>`
в `util_remixapi.h/.cpp`. Wire packet содержит ровно 140 bytes:

| Смещение | Содержимое |
|---:|---|
| 0 | uint32 declared byteSize = 140 |
| 4 | uint32 CameraInfo sType |
| 8 | uint32 camera type: WORLD / SKY / VIEW_MODEL |
| 12 | 16 исходных float32 view, 64 bytes |
| 76 | 16 исходных float32 projection, 64 bytes |

Pointers и native padding не передаются. Client отклоняет null info,
неизвестные sType/type, non-null pNext и NaN/Inf до отправки. Parametrized
extension не поддерживается. Server сначала потребляет один полный data item,
проверяет оба размера, затем использует общий serializer; output остаётся
нетронутым при отказе. Поддерживается unaligned wire address.

Сервер вызывает свой `g_remix.SetupCamera` и **всегда** возвращает его error
code через UID-matched `Bridge_Response`, независимо от опции
`sendAllServerResponses`. Client ждёт этот response с существующим ack timeout.
Если server API отсутствует — NOT_INITIALIZED; malformed camera — INVALID_ARGUMENTS.
SUCCESS означает возврат actual renderer API, который сам ставит работу в CS queue;
это ещё не доказательство точных GPU camera values. Потеря transport response
после отправки — **terminal fault: client пишет UID/result и завершает весь
host process через TerminateProcess с кодом `0xE052CA01`**, затем abort как
защита от неожиданного возврата TerminateProcess. Это не raster fallback и
не восстановление соединения. Поздний ответ UID N иначе остаётся в голове
очереди и блокирует следующие sync-команды N+1. Обычный server API error по
корректному UID потребляется и возвращается без termination; local invalid
input отклоняется до отправки. Политика ограничена новой camera-командой.

Закреплённый renderer обновляет каждый тип камеры только один раз за кадр.
Поэтому `SetupCamera` должен попасть в очередь до первого draw, который может
установить тот же тип камеры. Поздний API-вызов возвращает `SUCCESS`, но
`RtCamera::update` оставляет первое состояние. Это проверяется
[сценарием Camera](../../docs/skinning-fixture.md#история-движения) по экранным
векторам движения при переносе и повороте камеры. Игровой адаптер отдельно
проверяет окно первой подачи; транспортный ответ сам по себе этого не доказывает.

Оба компонента получили version `remix-main-camera-v1+b81a7b56`. Существующий
server startup сравнивает version аргумент client до установления канала и
отклоняет смешанную пару. SDK interface/stock renderer не менялись. Это
проверка протокольной пары, а не доказательство полной runtime совместимости.

Два Meson изменения относятся к сборке: отдельное имя версии и возможность
собирать client/server вместе с test targets, чтобы повторно использовать util
library. Wrapper выбирает только x86 client / x64 server и camera test каждого
типа; launcher, остальные configurations и весь renderer не собираются.


## Сборка

`Run-Live.py` использует общий собственный `winx_owned_process.py`; закрытый
каталог исследования для запуска не нужен. `--memory-limit-mib` задаёт предел
commit собственного job, `--reserve-mib` сохраняет доступную системную память
(по умолчанию 4096 и 512 МиБ). Лимит выбирают по текущим ресурсам. При нехватке
запаса прекращается только принадлежащий стенду job; такой результат не PASS.

[Prepare-Bridge.ps1](../../scripts/patches/direct-camera-bridge/Prepare-Bridge.ps1) подготавливает отдельную рабочую копию по закреплённой ревизии и проверяет патч. [Build-Bridge.ps1](../../scripts/patches/direct-camera-bridge/Build-Bridge.ps1) собирает выбранные компоненты. [Тесты камеры](../../tests/patches/direct-camera-bridge/Test-Camera.ps1) и [изолированный live-стенд](../../tests/patches/direct-camera-bridge/Prepare-Live.ps1) находятся в тестовой области. Игровую совместимость пары и GPU-путь необходимо оценивать отдельно от успешной сборки.
