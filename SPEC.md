# SPEC.md — Zalt

## 1. Цель и ценность
- Одна главная задача: включать и выключать обход DPI (ядро zapret2 из дистрибутива Flowseal) из красивого окна в один клик — без .bat и консоли.
- Кто пользователь: владелец Windows-ПК, которому нужны Discord и YouTube.
- Критерий приёмки: запустить `Zalt.exe` → «Тест» → через несколько минут таблица стратегий с подсветкой лучшей → «Применить» → «Включить» → Discord и YouTube открываются; статус показывает активную стратегию; закрытие окна сворачивает в трей; при включённом автозапуске после входа в Windows обход поднимается сам.
- Что НЕ входит в MVP: свой DPI-движок, патч winws2, Linux/macOS, мобильные, тонкая ручная правка lua/аргументов.

## 2. Стек
- C# / WPF, `net10.0-windows`, .NET 10 SDK 10.0.403.
- Без внешних NuGet: System.Text.Json, System.Windows.Forms (трей), System.IO.Compression (распаковка zip).
- Данные: `%APPDATA%\Zalt\settings.json`, логи, результаты тестов.
- Дистрибутив zapret: скачивание с GitHub Releases `Flowseal/zapret-discord-youtube` (ядро zapret2, `winws2.exe`) или выбор существующей папки.
- Платформа запуска: Windows 10/11 x64, права администратора (WinDivert).

## 3. Команды
- Сборка: `dotnet build src/Zalt/Zalt.csproj`
- Запуск: `dotnet run --project src/Zalt`
- Публикация: `dotnet publish src/Zalt -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o dist`
- Проверка: ручной smoke-тест окна + запуск/остановка winws2.

## 4. Структура проекта
```
D:\Projects\zalt\
  SPEC.md
  DEV-JOURNAL.md
  src\Zalt\            — WPF-приложение
    Services\          — настройки, zapret, процессы, автозапуск, тесты
    Models\            — модели данных
    Themes\            — тёмная тема, стили
  dist\                — опубликованный Zalt.exe
```

## 5. Границы (✅ / ⚠️ / 🚫)
- ✅ Всегда: собирать после каждого среза; читать файл перед правкой; работать с папкой zapret только через её .bat/процессы.
- ⚠️ Спросить: новые зависимости; изменение формата settings.json; правка файлов дистрибутива zapret.
- 🚫 Никогда: секреты в коде/логах; править `bin/`, `lua/`, `lists/` дистрибутива; удалять пользовательские данные; оставлять приложение нерабочим без папки zapret (должен быть онбординг «скачать/выбрать папку»).

## 6. Данные и модель
- `Settings { ZapretDir, SelectedStrategy, AutoStart, CloseToTray, MinimizedOnStart }`
- `Strategy { FileName, DisplayName }` — из `general*.bat` в папке zapret.
- `TestTargetResult { Target, Success, Detail }`, `TestResult { Strategy, Score, Targets[], Timestamp }`.
- Внешние источники: GitHub API `repos/Flowseal/zapret-discord-youtube/releases/latest`; файлы `utils/targets.txt`, `utils/test zapret.ps1` (справочник логики теста).

## Чек-лист задач
1. Каркас WPF + тёмная тема + главный экран со статусом и кнопкой Вкл/Выкл.
2. Настройки, поиск/скачивание zapret, список стратегий.
3. Запуск/остановка winws2 через .bat, логи.
4. Автозапуск через Планировщик задач (включение/выключение).
5. Автотест стратегий с прогрессом, таблицей и «Применить лучшую».
6. Трей, один экземпляр, полировка, публикация exe.

## Журнал решений
- 2026-12-05 — Zalt = GUI-обёртка над дистрибутивом Flowseal (zapret2, winws2.exe), не форк движка. WPF/.NET 10, без NuGet.
- 2026-12-05 — Автозапуск через `schtasks` (ONLOGON, highest privileges), чтобы не было UAC-окна при входе.
