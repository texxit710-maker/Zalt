# DEV-JOURNAL — Zalt

## 2026-12-05 — старт
- Создан проект WPF `src/Zalt` (.NET 10), папка `D:\Projects\zalt`.
- Изучен дистрибутив Flowseal 2.0.0 (ядро zapret2):
  - стратегии — `general*.bat` в корне, запускают `bin\winws2.exe` через `start /min`;
  - `service.bat` даёт переменные (`load_game_filter`, `load_youtube_ws`, `load_user_lists`);
  - `utils\test zapret.ps1` — автотест (curl, цели из `utils\targets.txt`), берём его логику за образец;
  - тест убивает `winws`/`winws2`, запускает батник, ждёт процесс, проверяет HTTP/TLS/ping.
- Решение: Zalt управляет батниками как чёрным ящиком, winws2 отслеживаем по имени процесса; тест реализуем нативно на C# (HttpClient) с прогрессом.

## 2026-12-05 — MVP готов
- Реализовано:
  - тёмный Fluent-интерфейс: сайдбар, обзор, стратегии, автотест, настройки;
  - определение/скачивание дистрибутива Flowseal с GitHub (zip, распаковка в `%LOCALAPPDATA%\Zalt\zapret`);
  - запуск/остановка стратегии через `.bat`, отслеживание `winws2.exe`, лог;
  - автотест всех 24 стратегий (Discord/YouTube/Google/Cloudflare, HTTP+ping, «Применить лучшую»);
  - автозапуск через `schtasks` (ONLOGON, HighestAvailable, аргумент `--autostart`, вкл/выкл);
  - трей, один экземпляр, закрытие в трей, иконка `zalt.ico`;
  - обработка конфликта: если служба `zapret` из другой установки RUNNING — карточка-предупреждение и предложение остановить/удалить её.
- Проверено на этой машине:
  - скачивание 2.0.0 и 24 стратегии; запуск `general.bat` → winws2;
  - автотест: 24 стратегии ≈ 80 с, лучшая ALT (Discord 4/4, YouTube 3/4);
  - UI: выбор стратегии и запуск/остановка из окна, статус «Обход включён»;
  - автозапуск: задача создаётся/удаляется, команда `Zalt.exe --autostart`, RunLevel Highest;
  - закрытие в трей (процесс жив, окно скрыто).
- Публикация: self-contained win-x64 в `dist\Zalt`, zip `dist\Zalt-1.0-win-x64.zip` (~70 МБ).
- Single-file: `dist-single\Zalt.exe` (~72 МБ, сжатие включено), проверен запуск.
- GitHub: https://github.com/texxit710-maker/Zalt, релиз v1.0.0 с `Zalt.exe`.

## Дальше (идеи)
- Проверка обновлений zapret из UI.
- Выбор целей теста, ручной запуск отдельного конфига.
- Управление списками доменов (`list-general-user.txt`) из UI.
- Подпись exe (сейчас SmartScreen может предупреждать).
