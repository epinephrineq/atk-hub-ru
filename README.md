# ATK HUB — Русификатор и генератор установщика

Исправленный и вычитанный русский перевод для настольного клиента **ATK HUB** (Windows), включая интерфейс, настройки мыши/сенсора/макросов, подсказку в системном трее, виджет батареи на панели задач и запасные уведомления.

> **Текущая поддерживаемая версия:** `ASAR v88 / App v33` (`CUR_ASAR_VERSION: 88`, `APP_VERSION: 33`), релиз `v88-app33.2`.

## Возможности

- **Улучшенный русский перевод основного интерфейса (`resources\main\app.asar`)**:
  - `static/RU-BDmXvbB1.js` (`5 080` строк) — единая терминология для настроек мыши, DPI, сенсора, макросов, прошивки, сопряжения и общих разделов; вычитаны буква «ё», типографика (`«»`, `–`, `—`, `…`, `2.4 ГГц`, `с`), убраны полноширинные скобки `（...）`, дублирование слов в подсказке пресетов, канцелярит и англицизмы.
  - `static/RU-D8PRuv0w.js` (`763` строки) — синхронизированы `685` ключей, убраны китайские вкрапления, сохранены правильные плейсхолдеры `{0}`, выровнены «ё», `…`, `2.4 ГГц`.
  - `static/RU-BZm_xdGx.js` (`226` строк) — системные макросы Lua.
- **Перевод захардкоженных UI-строк вне словарей (`locales/main_patches.json`)**:
  - `22` файла в `resources\main\app.asar` (`825` замен):
    - **«Тест клавиш»** (`KeyboardTest`: клавиатура, мышь, HID-устройства — **0** оставшихся иероглифов);
    - **Компоненты `useDevice-CBIM0Bf7.js`**: `MyDeviceV3`, `OnboardingGuide`, `EffectAdvancedParams`, `VelotaCustomLightPresetPanel`, `ScreenImageUpload`, `PixelGrid`, `InternetCafeModeDialog`, `ScoreComposer`, `DemoKeymapEditor`, `MacroDetailDialog`, `TGLChangeKey`, `DesktopOnlyGuide`, предпросмотр профилей, фолбэк-названия подсветок и маршруты;
    - **Плавающая панель / общие модули**: `FloatingToolbar*`, `FloatingSelectionOverlayPage`, `bootstrap`, `CalibrationDialog`, `useCustomLightPresets`, `AtkColorPicker`, `plugin-market`, `load-pc-script-page`, `bykb-keyboard-controller`, `keyboard-info.util`, `via`, `keyboard.code-map`, `profile-utils`, `gif-import`, `image-to-frame`, `base-hid-device`, `auth-session`, `index-4K1MOpoR`, `filter-CgcTL5ku`, `SvgIcon` (API-ошибки).
- **Перевод трея, панели задач, диалогов и уведомлений (`resources\app.asar`)**:
  - Точечные замены через `locales/shell_patches.json` (`63` замены в `dist-electron/main/index.js`, `dist/notification/assets/Home-Cw9oKySU.js` и `dist/notification/assets/index-DmUEvfDV.js`):
    - Трей и виджет батареи на панели задач: *«Спящий режим»*, *«В сети»*, *«Зарядка»*, *«Сон»*.
    - Запасные уведомления о батарее и системе.
    - Windows-диалоги выбора/сохранения файлов, системные предупреждения (`Обновление`, `Сбой службы`, `Ошибка проверки лицензии`, перезагрузка), статусы служб `bykb-*`, автономное плавающее окно выделения, запасной трей и состояния питомца.
- **Компактный WinForms-установщик (`ATK_HUB_RU_Installer.exe`, ~196 КБ)**:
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
│   ├── main_patches.json      # Точечные замены видимых CJK-строк в resources\main\app.asar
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
3. Сверьте фрагменты в `locales/main_patches.json` и `locales/shell_patches.json` с новыми архивами `app.asar`.
4. Пересоберите установщик через `build_installer.bat`.
