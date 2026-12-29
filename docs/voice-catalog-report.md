# Отчёт по восьми этапам голосового каталога

## Результат

1. Исходная проверка прошла 249 тестов (233 Core и 16 App). До переноса
   зафиксированы точные аргументы, confidence, приоритет сайта и остановка при ошибке.
2. Добавлены неизменяемые DTO v1, локальные привязки и проверка снимка.
   Привязка не сериализуется в каталог.
3. Перенесены встроенные действия из таблицы ниже. Сохранены ID обработчиков,
   порядок их регистрации, исходные правила и переключатели PlayPause и Mute.
4. Миграция закрепляет GUID за ключами приложений и сайтов. Добавлены
   пользовательские фразы и псевдонимы, а также включённые непустые сценарии.
   Шаги, ограничение глубины 3 и лимит 20 команд остались в движке.
5. Пакеты используют общий словарь на файл. JS получает проверенный блок
   voice. Dota 2 сохраняет payload с heroId, прежний execute и проверку доступа.
   Старые JS без voice работают штатно и не экспортируются.
6. DI использует существующие экземпляры команд. Настройки и сценарии отзывают
   снимок при сохранении. Добавлены справка из определений, экспорт в Stream и CLI.
7. Подменяемая диагностика запускается только при исходном пропуске перед
   планировщиком. Источник по умолчанию отсутствует. Ответ не вызывает
   маршрутизацию, JS, сценарий или системное действие.
8. Проверены ограничения пакетов, изоляция источников, ревизии, отказ при
   неоднозначности, фильтрация приватных полей, ошибки и отмена диагностики.

## Покрытие

| Источник и локальный обработчик | ID голосовых действий |
| --- | --- |
| builtin · media.control | media.play_pause, media.next, media.previous, media.stop, media.volume_up, media.volume_down, media.mute |
| builtin · client.navigate | navigation.settings, navigation.scenarios |
| builtin · system.datetime | system.time, system.date |
| builtin · assistant.help | assistant.help |
| builtin · discord.call.respond | discord.accept, discord.decline, discord.hang_up, discord.dismiss_or_hang_up |
| builtin · application.open и website.open | application.open с builtin/applications и website.open с builtin/sites |
| builtin · application.action | application.default_browser.open, application.microsoft_word.open, application.microsoft_excel.open, application.steam.open, application.steam.open_library |
| builtin · application.action, префикс application.yandex_music. | open, start_my_wave, play_pause, next, previous, stop, volume_up, volume_down, mute, unmute |
| scenario | GUID включённого сценария с произносимым триггером и командами |
| декларативный пакет | локальный ID команды с разрешённым обработчиком |
| egorik.dota2.hero-picker | hero.pick с аргументом hero и словарём egorik.dota2.hero-picker/heroes |

Локальными остаются поисковые запросы, калькулятор, прямой URL, текст заметок
Word, поиск в Excel, игры Steam с произвольным названием, поиск музыки и
громкость в процентах. Склонения, исправление границ слов, разговорные
преобразования и другие алгоритмические варианты штатного парсера не
разворачиваются в каталог. Строки с путями и адресами исключаются.
Нет редактора дополнительных фраз в UI.

## Проверки

| Проверка | Результат |
| --- | --- |
| dotnet restore Egorik.slnx | успешно |
| dotnet build Egorik.slnx --no-restore | 0 ошибок, 0 предупреждений |
| dotnet test Egorik.slnx --no-restore | 271 Core + 16 App, все 287 прошли |
| dotnet format Egorik.slnx --verify-no-changes --no-restore | код 0 |
| dotnet run в режиме экспорта | schemaVersion 1, 33 встроенных действия и 2 словаря, временный снимок удалён |
| 2 действия, 1000 объектов | один экземпляр словаря и один словарь в JSON, 1001 объект отклонён |
| 10 поставщиков по 100 действий | 1000 независимых ключей в одном снимке |
| 17 и 1000 действий одного пакета | оба отклонены без частичной регистрации, для 1000 первым сработал лимит размера |

В одном прогоне Debug на 100 одинаковых запросах к 1000 объектам
линейная проверка по прежнему алгоритму заняла 269,306 мс и выделила
61 510 024 байта, поиск по прогретому общему индексу занял 0,147 мс и
выделил 17 560 байт. Измерялись время и выделения текущего потока внутри
теста SharedDictionaryIsReadOnceAndLimitsAreIndependent. Построение индекса,
резидентная память процесса и задержка модели в этот замер не входят.

Ручной запуск выполнен в режиме CLI. Второй графический экземпляр рядом с
работающим Release не запускался. Управление реальной игрой, микрофон,
системные действия и внешний API не проверялись. Тесты используют заглушки.

## Совместимость и дальнейшая работа

Лимиты API v1 составляют 16 команд, 1000 объектов на словарь, 128 КиБ на
манифест и 512 КиБ на файл данных. Подробности и новые требования к
[плагинам](plugins.md) включают перезапуск после замены пакета и повторное
подтверждение доверия к Dota 2 версии 1.1.0. Старый хост отклонит поле voice.

Разработчику GoML потребуется загрузчик [снимка v1](voice-catalog.example.json),
разрешение ссылок, атомарное обновление индекса и сверка ревизии.
[Инструкция обмена](voice-catalog.md) описывает проверки и форму ответа.
Репозиторий GoML, его рабочий файл и модель не изменялись. Реальный транспорт,
сравнение на пропусках Vosk с триграммным поиском и оценка ложных срабатываний
остаются на этапе совместной проверки. Автоисполнение не реализовано.

## Изменённые и добавленные файлы

Пути сгруппированы по каталогам. Перечислены только файлы этой задачи.

* `src/Egorik.Core/Commands/Voice/` — VoiceContracts.cs, VoiceCatalogService.cs, VoiceDiagnostics.cs.
* `src/Egorik.Core/` — AssistantEngine.cs, Applications/DiscordCallPhrases.cs,
  Commands/CommandHelpCatalog.cs, Configuration/AssistantSettings.cs, Plugins/PluginContracts.cs.
* `src/Egorik.Infrastructure/Commands/` — MediaCommand.cs, NavigationCommand.cs,
  DateTimeCommand.cs, HelpCommand.cs, DiscordCallCommand.cs, OpenApplicationCommand.cs,
  OpenSiteCommand.cs, ApplicationActionCommand.cs.
* `src/Egorik.Infrastructure/` — Persistence/JsonAssistantSettingsService.cs,
  Persistence/JsonScenarioRepository.cs, Plugins/JsonPluginCatalog.cs,
  Plugins/DeclarativePluginCommand.cs, Plugins/JavaScriptPluginCommand.cs,
  Platform/DesktopDotaHeroPicker.cs.
* `src/Egorik.App/` — Bootstrapper.cs, Program.cs, ViewModels/MainViewModel.cs.
* `plugins/egorik.dota2.hero-picker/` — plugin.json, plugin.js.
* `tests/Egorik.Core.Tests/` — Egorik.Core.Tests.csproj, AssistantEngineTests.cs,
  AssistantSettingsMigrationTests.cs, PluginTests.cs, VoiceCatalogTests.cs, VoiceSuggestionTests.cs.
* `docs/` — plugins.md, voice-catalog.md, voice-catalog.example.json, voice-catalog-report.md.
