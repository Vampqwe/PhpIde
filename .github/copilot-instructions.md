# Инструкции проекта PhpIde

## Назначение и стек

- Это портативная Windows WPF IDE для PHP, построенная на .NET 10, CommunityToolkit.Mvvm и AvalonEdit.
- Основное решение находится в `src/MyPhpIde.slnx`; проекты разделены на:
  - `src/MyPhpIde.Core` — модели, настройки и общие пути.
  - `src/MyPhpIde.Infrastructure` — процессы Apache/MariaDB, конфиги, Git, LSP/Xdebug и линтер PHP.
  - `src/MyPhpIde.UI` — WPF-представление и MVVM-код.
- Сохраняйте разделение слоев: Core не должен ссылаться на Infrastructure/UI; Infrastructure не должен зависеть от WPF; ViewModel общается с сервисами Infrastructure.

## Работа с кодом

- Соблюдайте существующий стиль C#: 4 пробела, namespaces с точкой с запятой, nullable reference types и `readonly` для неизменяемых зависимостей.
- Для UI-состояния используйте `[ObservableProperty]` и `[RelayCommand]` из CommunityToolkit.Mvvm. Не создавайте ручные свойства и команды там, где подходит существующий генератор.
- Добавляйте асинхронные операции через `Task`/`async` и проверяйте обновления UI через `Application.Current?.Dispatcher.InvokeAsync(...)`, следуя паттерну `MainViewModel`.
- Сохраняйте логирование через Serilog. Не логируйте GitHub-токены, пароли и иные секреты.
- Для JSON используйте `System.Text.Json`, `JsonPropertyName` и существующие методы `Save`/`Load`, если логика относится к настройкам или манифесту проекта.
- Не изменяйте резервные копии `*.bak_*` и заведомо сломанный файл `*.broken_*`.
- Не удаляйте и не переписывайте сгенерированные или runtime-файлы в исходниках: они игнорируются Git и создаются приложением/сборкой.

## Windows и portable-runtime

- Считайте приложение Windows/x64. Для работы WPF и запуска `.exe` используйте Windows-хост с установленным .NET SDK и Visual C++ Runtime.
- Корень portable-дистрибутива определяйте через `AppPaths.RootDirectory`; не используйте жестко заданные диски или локальные пути разработчика.
- Пути для Apache, PHP и MariaDB в конфигурационных файлах должны иметь прямые слеши. Используйте `AppPaths.ToUnixSlashes(...)`, а не `.Replace("\\", "/")` локально.
- Не передавайте `--port` в `mariadb-install-db.exe`; порт задается в `my.ini` для `mysqld.exe`.
- Системные таблицы MariaDB нужно инициализировать установщиком, затем запускать сервер и создавать базы проекта отдельным SQL-запросом.
- Не запускайте WinExe или запуск серверов в обход `ServerProcessManager`; не оставляйте orphan-процессы Apache/MariaDB/PHP.
- При изменениях портов используйте `PortManager`, резервируйте порты и синхронизируйте Apache, phpMyAdmin и MariaDB через `ProjectManifest`/`ConfigGenerator`.
- Не вызывайте UAC при обычном запуске IDE. Установку VC++ Redist запускайте с `Verb = "runas"` только после проверки отсутствия Runtime.

## Проекты и runtime-пути

- `ProjectManifest` описывает `.phpideproj` и поля проекта (`rootPath`, `phpVersion`, порты, `documentRoot`, Xdebug).
- Проекты создаются и хранятся через `AppPaths.ProjectsDirectory`; runtime-модули находятся через `AppPaths.RuntimeDirectory`.
- Каталоги `runtime/conf/generated`, `runtime/temp`, `runtime/mariadb/data`, `app`, `dist`, `logs`, `projects`, `bin` и `obj` считаются сгенерированными/локальными и не коммитятся.
- При изменении структуры папок обновляйте `AppPaths`, а не вычисляйте относительные пути внутри отдельных сервисов.

## Сборка и проверка

- Используйте решения и проекты:
  - `dotnet restore src/MyPhpIde.slnx`
  - `dotnet build src/MyPhpIde.slnx`
- Для опубликованного portable-дистрибутива используйте PowerShell-скрипты из корня репозитория:
  - `.\build-release.ps1`
  - `.\clean-build.ps1`
- Запускайте тестовый проект через `dotnet test src/MyPhpIde.Tests/MyPhpIde.Tests.csproj --no-restore`.
- Внимание: проект нацелен на `net10.0`/`net10.0-windows`, WPF-проект требует Windows и RID `win-x64`; сборка не является headless-проверкой.
- Перед завершением изменений в инфраструктуре дополнительно проверяйте релевантный Windows-сценарий вручную.
- Минимальная проверка для изменений ConfigGenerator: сгенерировать конфиги и проверить отсутствие обратных слешей в HTTP/PHP/MariaDB-конфигурациях.
- Минимальная проверка для изменений процессов: запустить/остановить Apache и MariaDB, проверить освобождение портов и отсутствие повторного запуска.
