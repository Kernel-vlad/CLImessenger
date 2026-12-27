# CLImessenger

Месенджер 1-на-1 на C# / .NET із трьома режимами роботи:
- **ПК (CLI)** — консольний застосунок (`CliMessenger.csproj`, `.NET 10`).
- **ПК (Windows GUI) та Android** — графічний застосунок на **.NET MAUI** (`CliMessenger.Maui`, `.NET 11`).
- **Інтернет-ретранслятор** — легкий WebSocket-сервер (`CliMessenger.Relay`, `.NET 10`) для підключення **з будь-якої мережі** за парою *«назва кімнати + пароль»*.

Прямий TCP-режим для локальної мережі та `localhost` повністю збережено.

## Структура проєкту

```text
.
├── CliMessenger.slnx                  # Основне рішення: Core + CLI + Relay + Tests
├── CliMessenger.Mobile.slnx           # Мобільне/GUI рішення: Core + MAUI (Android + Windows)
├── CliMessenger.csproj                # ПК CLI-застосунок (net10.0)
├── Program.cs                         # Точка входу CLI (TCP та Relay режими)
├── Configuration/CliOptions.cs        # Розбір аргументів командного рядка
├── Ui/                                # Консольний інтерфейс і редактор рядка
├── CliMessenger.Core/                 # Спільна бібліотека (net10.0)
│   ├── Protocol/                      # Конверт, типи, source-gen JSON, валідація
│   ├── Networking/                    # IChatConnection, TCP і WebSocket транспорти
│   └── Chat/                          # Рукостискання, сесія, історія, RoomCredentials, ChatConnector
├── CliMessenger.Relay/                # ASP.NET Core WebSocket-сервер (net10.0) + Dockerfile
├── CliMessenger.Maui/                 # .NET MAUI застосунок (Android + Windows, чистий C# UI)
└── tests/CliMessenger.Tests/          # xUnit-тести (юніт + інтеграційні Relay-тести)
```

## Збірка та тести

Основне рішення (працює без MAUI workload-ів):

```bash
dotnet build CliMessenger.slnx
dotnet test CliMessenger.slnx
```

MAUI (потрібні workload-и `android` та `maui-windows`):

```bash
# Windows GUI
dotnet build CliMessenger.Maui/CliMessenger.Maui.csproj -f net11.0-windows10.0.19041.0

# Android APK
dotnet build CliMessenger.Maui/CliMessenger.Maui.csproj -f net11.0-android
```

## Запуск ПК-версії (CLI)

### 1. Прямий TCP-режим (localhost / LAN)

Термінал 1 (хост):

```bash
dotnet run -- --host --nick Alice
```

Термінал 2 (клієнт):

```bash
dotnet run -- --connect --nick Bob
```

Для локальної мережі вкажіть `--address 0.0.0.0` на хості й IP хоста на клієнті:

```bash
dotnet run -- --host --nick Alice --address 0.0.0.0 --port 6000
dotnet run -- --connect --nick Bob --address 192.168.1.10 --port 6000
```

### 2. Режим Інтернет-ретранслятора (будь-яка мережа)

Обидва учасники вводять **ту саму назву кімнати та пароль**. Роль (`host`/`client`) призначається автоматично: хто зайшов першим — чекає співрозмовника. Пароль **не зберігається на диску** та **не передається на сервер у відкритому вигляді** (клієнт обчислює `PBKDF2-SHA256` токен із прив'язкою до назви кімнати).

```bash
# Учасник 1
dotnet run -- --relay wss://your-relay.example.com --room my-chat --nick Alice

# Учасник 2 (у будь-якій іншій мережі, або через MAUI на телефоні)
dotnet run -- --relay wss://your-relay.example.com --room my-chat --nick Bob
```

Пароль запитується інтерактивно з прихованим введенням (`Room password for 'my-chat': `). Для скриптів/тестів підтримується змінна оточення `CLIMES_ROOM_PASSWORD`.

## Параметри CLI

| Параметр | Опис |
| --- | --- |
| `--host` | Прямий TCP: слухати одного співрозмовника (`127.0.0.1` за замовчуванням). |
| `--connect` | Прямий TCP: підключитися до хоста. |
| `--relay <url>` | Інтернет-режим: URL WebSocket relay-сервера (`wss://...` або `ws://...` локально). |
| `--room <name>` | Назва кімнати для `--relay` (3–64 символи; пароль вводиться інтерактивно). |
| `--nick <name>` | Локальний нік (1–32 символи, обов'язково). |
| `--port <port>` | TCP-порт, 1–65535 (типово `5050`, лише для TCP-режиму). |
| `--address <ip>` | IP-адреса для прослуховування/підключення (типово `127.0.0.1`, лише для TCP-режиму). |
| `--data-dir <path>` | Каталог для локальної історії повідомлень. |
| `-h`, `--help` | Показати довідку. |

## Запуск і деплой `CliMessenger.Relay`

Локально (для тестування):

```bash
dotnet run --project CliMessenger.Relay/CliMessenger.Relay.csproj
```

Сервер піднімається з ендпоінтами:
- `GET /health` — перевірка стану (`ok`).
- `GET /ws/room` — WebSocket для кімнат (`KeepAliveInterval = 20 с`, ліміт кадру `16 КіБ`, максимум `2` учасники на кімнату, rate-limit `5` невдалих спроб пароля за хвилину на IP/кімнату, TTL очікування `10` хв).

У `CliMessenger.Relay/Dockerfile` готовий multi-stage образ для деплою на **Render**, **Fly.io** або **Railway** (автоматично читає змінну `PORT`, платформа видає HTTPS/`wss://`).

Для тестування з Android-емулятора проти локального relay вказуйте URL `ws://10.0.2.2:<port>`.

## MAUI-застосунок (Android + Windows)

- У режимі **Інтернет (Relay)**: зберігаються `Relay URL`, `нікнейм` і `назва кімнати` (`Preferences`), а **пароль кімнати вводиться щоразу й ніколи не зберігається на пристрої** (очищується одразу після входу в чат і при поверненні назад).
- У режимі **Локальна (TCP)**: підтримує `Host` (показує локальні LAN IPv4-адреси) і `Connect`.
- Історія зберігається локально у `FileSystem.AppDataDirectory` у тому самому JSONL-форматі, що й у CLI.
- У Windows-версії чат адаптований під десктопне вікно та підтримує надсилання по `Enter`.

## Обмеження поточної версії

- Рівно два учасники на кімнату/сесію; немає групових чатів чи передачі файлів.
- Прямий TCP-режим не шифрується (призначений для локальної мережі/VPN).
- У режимі Relay трафік шифрується TLS (`wss://`) між клієнтом і сервером; наскрізне шифрування (E2EE) між клієнтами можна додати наступним етапом поверх похідного ключа кімнати.
- Фонові push-сповіщення (коли мобільний додаток закрито) наразі не реалізовані.
