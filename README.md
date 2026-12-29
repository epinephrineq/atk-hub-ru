# ATK HUB — Русификатор и генератор установщика

Исправленный и вычитанный русский перевод для настольного клиента **ATK HUB** (Windows), включая интерфейс, настройки мыши/сенсора/макросов, подсказку в системном трее, виджет батареи на панели задач и запасные уведомления.

> **Текущая поддерживаемая версия:** `ASAR v88 / App v33` (`CUR_ASAR_VERSION: 88`, `APP_VERSION: 33`).

## Возможности

- **Улучшенный русский перевод основного интерфейса (`resources\main\app.asar`)**:
  - `static/RU-BDmXvbB1.js` (`5 080` строк) — единая терминология для настроек мыши, DPI, сенсора, макросов, прошивки, сопряжения и общих разделов; допереведены оставшиеся английские блоки и новые разделы v88 (`hexKey`, `keymapPresets`, `bitProfile`, `mouseFunction.calibration`, `hallSwitch`, `mouseModelCorrection`, `setting.taskbarBattery`, `abyFriend`).
  - `static/RU-D8PRuv0w.js` (`763` строки) — синхронизированы `685` ключей, убраны все `9` китайских вкраплений (`Fn Lock`, `Fn Unlock`, `Null` и др.), сохранены правильные плейсхолдеры `{0}`.
  - `static/RU-BZm_xdGx.js` (`226` строк) — системные макросы Lua.
- **Перевод трея, панели задач и уведомлений (`resources\app.asar`)**:
  - Точечные замены через `locales/shell_patches.json` (`15` замен в `dist-electron/main/index.js`, `dist/notification/assets/Home-Cw9oKySU.js` и `dist/notification/assets/index-DmUEvfDV.js`):
    - Трей: *«Спящий режим»*, *«В сети»*, *«Зарядка»*.
    - Виджет батареи на панели задач: *«Зарядка»*, *«Сон»*.
    - Запасные уведомления о батарее и системе.
- **Компактный WinForms-установщик (`ATK_HUB_RU_Installer.exe`, ~158 КБ)**:
  - Не содержит проприетарных бинарников ATK HUB — вшивает только сжатые модули локализации и правила патча.
  - Автоматически запрашивает права администратора (`requireAdministrator`).
  - Сам ищет папку установки ATK HUB (есть кнопка «Обзор...»).
  - Ведёт отдельные резервные копии с метаданными версии (`app.asar.bak` + `app.asar.bak.meta`) и **не допускает отката новой версии на устаревший бэкап**.
  - Пересчитывает размеры, смещения и SHA-256 (включая хеши 4-МБ блоков) в заголовке ASAR.
  - Перезапускает `ATK HUB.exe` через `explorer.exe` без привязки к консоли.

## Установка

1. Скачайте `ATK_HUB_RU_Installer.exe` со страницы **Releases** (или соберите из исходников, см. ниже).
2. Запустите `ATK_HUB_RU_Installer.exe` и подтвердите запрос прав администратора.
3. Нажмите **«Установить русификацию»**.
4. Для полного отката на оригинал нажмите **«Восстановить оригинал»**.

## Структура проекта

```text
├── build_installer.py         # Сборщик ATK_HUB_RU_Installer.exe (Python + csc.exe)
├── build_installer.bat        # Запуск сборки в один клик
├── installer_src/
│   ├── Installer.cs           # C# WinForms-установщик и ASAR-патчер (C# 5 / .NET 4.x)
│   └── app.manifest           # Манифест UAC (requireAdministrator) и DPI-awareness
├── locales/
│   ├── meta.json              # Целевая версия ASAR/App и список модулей RU-*
│   ├── exports.json           # Таблица именованных экспортов ES-модулей
│   ├── shell_patches.json     # Точечные замены строк для resources\app.asar
│   ├── RU-BDmXvbB1.json       # Основной словарь интерфейса
│   ├── RU-D8PRuv0w.json       # Дополнительный словарь
│   └── RU-BZm_xdGx.json       # Системные макросы (Lua)
├── apply_patch.ps1            # Резервный PowerShell-скрипт установки (UTF-8 BOM)
├── install_translation.bat    # Лаунчер для apply_patch.ps1
├── restore_backup.ps1         # Резервный PowerShell-скрипт отката (UTF-8 BOM)
└── restore_backup.bat         # Лаунчер для restore_backup.ps1
```

## Сборка установщика из исходников

Требования:
- Windows 10/11 (встроенный `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).
- Python 3.
- Опционально: `node` (для проверки синтаксиса ES-модулей через `node --check`).

Запустите `build_installer.bat` или:

```powershell
python build_installer.py
```

Готовый `ATK_HUB_RU_Installer.exe` появится в корне папки.

## Обновление под новую версию ATK HUB

1. Проверьте `resources\app-env.json` (`CUR_ASAR_VERSION` и `APP_VERSION`).
2. Извлеките актуальные файлы `static/RU-*.js` из `resources\main\app.asar`, обновите словари и список экспортов в `locales/exports.json`, а также `locales/meta.json`.
3. Сверьте фрагменты в `locales/shell_patches.json` с новым `resources\app.asar`.
4. Пересоберите установщик через `build_installer.bat`.
