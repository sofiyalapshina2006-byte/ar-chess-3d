# Сборка и установка IPA для iPhone (БЕЗ Mac!)

Поскольку Apple разрешает компиляцию `.ipa` только через **Xcode на macOS** (а локальная виртуальная машина macOS требует ~45+ ГБ свободного места и Xcode), в проект уже встроена **готовая облачная сборка на бесплатных серверах Apple Mac (GitHub Actions / Codemagic)**.

Вам **не нужен Mac** — облачный сервер сам соберет `ARChess.ipa`, а вы скачаете его и установите на iPhone прямо с Windows!

---

## Способ 1 (Рекомендуемый — БЕЗ Mac, бесплатно): GitHub Actions
В проекте уже создан готовый файл [`.github/workflows/build-ios-ipa.yml`](../.github/workflows/build-ios-ipa.yml).

### Шаг 1. Загрузите папку `AR_Chess_Project` в GitHub
1. Создайте новый репозиторий на [GitHub](https://github.com/new) (например, `ar-chess-3d`).
2. Откройте PowerShell в папке `c:\Users\New\Desktop\HACKATON\AR_Chess_Project` и выполните:
   ```powershell
   git init
   git add .
   git commit -m "AR Chess 3D Android + iOS"
   git branch -M main
   git remote add origin https://github.com/ВАШ_НИК/ar-chess-3d.git
   git push -u origin main
   ```
   *(Файл `.gitignore` уже настроен — загрузится всего ~4 МБ без тяжелой папки `Library`.)*

### Шаг 2. Добавьте бесплатную лицензию Unity в GitHub Secrets
1. Откройте ваш репозиторий на GitHub -> **Settings -> Secrets and variables -> Actions -> New repository secret**.
2. Добавьте 3 секрета от вашего бесплатного аккаунта Unity:
   - `UNITY_EMAIL` — ваша почта Unity
   - `UNITY_PASSWORD` — ваш пароль Unity
   - `UNITY_LICENSE` — содержимое вашего файла лицензии (`C:\ProgramData\Unity\Unity_lic.ulf`)

### Шаг 3. Запустите сборку и скачайте `ARChess.ipa`
1. Перейдите во вкладку **Actions** -> выберите **Build iOS IPA (AR Chess 3D)** -> нажмите **Run workflow**.
2. Через ~10–15 минут облачный Apple Silicon Mac (`macos-14`) соберет проект в Xcode и прикрепит готовый файл **`ARChess-iOS-IPA` (`ARChess.ipa`)** внизу страницы запуска (раздел **Artifacts**).
3. Скачайте **`ARChess.ipa`** на свой Windows ПК.

---

## Способ 2 (Альтернатива — БЕЗ Mac): Codemagic
В проекте также уже добавлен готовый файл [`codemagic.yaml`](../codemagic.yaml):
1. Подключите тот же GitHub-репозиторий на [codemagic.io](https://codemagic.io/) (бесплатный тариф дает 500 минут/месяц на Mac mini M2).
2. Нажмите **Start new build** -> скачайте готовый **`Build/ARChess.ipa`**.

---

## Как установить `ARChess.ipa` на iPhone прямо с Windows (без Mac!)
1. Скачайте бесплатную программу **Sideloadly** ([sideloadly.io](https://sideloadly.io/)) на Windows (также нужен iTunes с сайта Apple).
2. Подключите iPhone к Windows-ПК по USB-кабелю.
3. Перетащите скачанный файл **`ARChess.ipa`** в окно Sideloadly, введите свой обычный **Apple ID** (платный Developer аккаунт не нужен!) и нажмите **Start**.
4. На iPhone откройте **Настройки -> Основные -> VPN и управление устройством** -> нажмите **Доверять** вашему Apple ID.
5. Запустите **AR Chess 3D** на iPhone, введите тот же Firebase URL, что и на Android, и играйте вдвоем!

---

## Способ 3: Если появится доступ к Mac + Xcode
1. Откройте `AR_Chess_Project/UnityProject` в Unity `6000.0.84f1` (с модулем iOS Build Support).
2. В верхнем меню нажмите **`AR Chess -> 3. Export iOS Xcode Project (for IPA on Mac)`**.
3. Откройте `Unity-iPhone.xcodeproj` в Xcode -> выберите Signing Team -> **Product -> Archive -> Distribute App**.
