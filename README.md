путь к проекту у меня на компьютере h:\Server\OSPanel\home\PhpIde\
# PHP IDE (Portable Windows Edition)

Самодостаточная среда разработки (IDE) для PHP-разработчиков под Windows. Не требует установки веб-серверов, баз данных и дополнительных инструментов в систему — всё окружение изолировано внутри дистрибутива и управляется из единого интерфейса.

---

## 🎯 Основные возможности

* **Редактор кода:** Подсветка синтаксиса для смешанных файлов (`PHP`, `HTML`, `JS`, `CSS`), сворачивание блоков кода (code folding), нумерация строк.
* **Полноценный IntelliSense:** Автодополнение кода, подсказки сигнатур при наведении (Hover), переход к определению (Go to Definition) и подсветка ошибок в реальном времени через LSP-сервер (`Phpactor`).
* **Пошаговая отладка (Xdebug 3):** Точки останова (breakpoints), просмотр стека вызовов и дерева локальных переменных/массивов.
* **Встроенные веб-инструменты:**
  * Вкладка **Preview** для мгновенного просмотра проекта.
  * Встроенный **phpMyAdmin** для управления базами данных.
  * Офлайн-справочник **PHP Manual** (статичный HTML) с мгновенным поиском.
* **Интеграция с Git и GitHub:** Локальные коммиты, ветки, просмотр изменений (diff) и работа с удаленными репозиториями GitHub прямо из IDE.
* **Встроенный терминал:** Интерактивная консоль (`PowerShell` / `CMD`) для работы с Composer и CLI-скриптами.
* **Управление окружением:** Автоматический поиск свободных портов, генерация конфигов на лету и переключение версий PHP на уровне проекта.

---

## 🛠 Технологический стек

### Основное приложение (.NET 10 + WPF)
* **UI & MVVM:** `WPF (.NET 8)` + `CommunityToolkit.Mvvm`
* **Система вкладок и панелей:** `Dirkster.AvalonDock`
* **Редактор кода:** `AvalonEdit` + кастомные схемы подсветки `.xshd`
* **LSP-клиент:** `OmniSharp.Extensions.LanguageClient`
* **Встроенный браузер:** `Microsoft.Web.WebView2` (для Preview, phpMyAdmin и PHP Docs)
* **Отладчик (Xdebug):** Самописный TCP-клиент на `System.Net.Sockets` по протоколу **DBGp**
* **Git и GitHub:** `LibGit2Sharp` + `Octokit.NET`
* **Терминал:** `Pty.Net` (резервный вариант — `ConPTY` через P/Invoke)
* **Логирование:** `Serilog` + `Serilog.Sinks.File`
* **Сериализация:** `System.Text.Json`

### Встроенные Portable-модули (`/runtime/`)
* **PHP:** `PHP 8.4 x64 Thread Safe` (поддержка нескольких версий, например `8.3` и `8.4`) + расширение `Xdebug 3.x`
* **Веб-сервер:** `Apache Lounge (x64)` — единый сервер для проектов (`VirtualHost`) и `phpMyAdmin` (`Alias`)
* **СУБД:** `MariaDB (x64)` — компактная и быстрая замена MySQL с полной совместимостью
* **LSP-сервер:** `Phpactor (phar)` — запускается на встроенном `php.exe` (не требует Node.js)
* **Администрирование БД:** `phpMyAdmin` (последняя стабильная версия)
* **Документация:** Статичный HTML-архив `PHP Manual` с `php.net`
* **Зависимости ОС:** `vcredist_x64.exe` (Visual C++ 2015–2022 Redistributable) и `WebView2 Bootstrapper`

---

## 📁 Архитектура директорий

```text
MyPhpIde/
├── MyPhpIde.exe                 # Исполняемый файл IDE
├── logs/                        # Централизованные логи
│   ├── ide.log                  # Логи самой IDE (Serilog)
│   ├── apache.log               # Вывод httpd.exe
│   ├── mariadb.log              # Вывод mariadbd.exe
│   ├── phpactor.log             # Логи LSP-сервера
│   └── xdebug.log               # Логи подключений Xdebug
├── runtime/                     # Изолированное окружение
│   ├── apache/                  # Бинарники Apache (httpd.exe)
│   ├── conf/                    # Сгенерированные рабочие конфиги (httpd.conf, php.ini, my.ini)
│   ├── php-8.3/                 # Дополнительная версия PHP
│   ├── php-8.4/                 # Базовая версия PHP (x64 TS + ext/php_xdebug.dll)
│   ├── mariadb/                 # Бинарники MariaDB (mariadbd.exe) и папка data/
│   ├── phpmyadmin/              # Исходники phpMyAdmin
│   ├── docs/                    # Офлайн-документация PHP (HTML)
│   └── tools/                   # phpactor.phar, vcredist_x64.exe
└── projects/                    # Папка проектов по умолчанию

Формат манифеста проекта (.phpideproj)
{
  "name": "test_project",
  "rootPath": "C:/projects/test_project",
  "phpVersion": "8.4",
  "apachePort": 8080,
  "mysqlPort": 3307,
  "documentRoot": "/public",
  "xdebugEnabled": true,
  "lastOpenedFiles": ["index.php", "config.php"]
}


⚠️ Критические детали реализации (учесть при написании кода)

Чтобы избежать типичных багов при работе с фоновыми процессами и portable-окружением на Windows, при разработке необходимо строго соблюдать следующие правила:
1. Инициализация MariaDB в portable-режиме:
Утилита mariadb-install-db.exe --datadir=... создает только системные таблицы и не принимает флаг --port (порт задается в my.ini при запуске самого сервера mariadbd.exe). Создавать стартовую базу данных проекта (например, test_project) нужно уже после первого запуска mariadbd.exe обычным SQL-запросом через MySqlConnector или консольный клиент mariadb.exe.
2. Права администратора при установке vcredist_x64.exe:
Запуск vcredist_x64.exe /install /quiet /norestart требует прав администратора (UAC). Чтобы сохранить строгий portable-режим без внезапных запросов UAC при старте, IDE должна сначала проверять наличие vcruntime140.dll в System32. Только при её отсутствии пользователю выводится диалоговое окно с кнопкой установки компонентов (запуск процесса с Verb = "runas").
3. Разделители путей в конфигах Apache и PHP:
При генерации httpd.conf и php.ini в ConfigGenerator необходимо принудительно заменять обратные слеши Windows \ на прямые / (path.Replace('\\', '/')). Apache на Windows корректно обрабатывает только прямые слеши в директивах LoadModule, Alias и DocumentRoot.

🗺 План разработки MVP (6–8 недель)


Этап	Задачи	Оценка срока
0. Инициализация
	Создание Solution в Visual Studio, подключение NuGet-пакетов, настройка Serilog, базовая структура папок	1 день
1. Каркас UI
	Главное окно WPF, разметка AvalonDock по схеме, StatusBar, архитектура тем (тёмная тема по умолчанию)	3 дня
2. Сервисы и окружение
	PortManager (автопоиск свободных портов), ConfigGenerator (шаблоны конфигов), ProcessManager (Apache + MariaDB)	4–5 дней
3. Веб-вкладки
	Интеграция WebView2 для вкладок Preview (Apache VirtualHost), phpMyAdmin (Alias /phpmyadmin) и PHP Docs	2–3 дня
4. Редактор и проекты
	AvalonEdit, .xshd подсветка PHP/HTML/JS, дерево файлов проекта, сохранение/загрузка .phpideproj	4–5 дней
5. IntelliSense (LSP)
	Интеграция OmniSharp + Phpactor, маппинг координат, CompletionWindow, HoverWindow, Go to Definition, панель PROBLEMS	2–3 недели
6. Отладка (Xdebug)
	TCP-клиент по протоколу DBGp (порт 9003), управление breakpoints, стек вызовов и дерево переменных в панели DEBUG	1.5–2 недели
7. Терминал и логи
	Встроенный терминал на Pty.Net (fallback: ConPTY), вывод логов процессов в панель OUTPUT	3–4 дня
8. Git и GitHub
	Интеграция LibGit2Sharp и Octokit.NET (статус файлов, commit, push, pull, переключение веток)	4–5 дней
9. Сборка и релиз
	Сохранение состояния панелей (layout), упаковка portable-сборки, проверка зависимостей (WebView2, VC++ Redist)

