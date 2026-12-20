# Настройка Firebase Realtime Database (за 2 минуты)

Чтобы два игрока (**Белые** и **Черные**) могли играть друг против друга в реальном времени с **Android** и **iPhone (iOS)**, выполните 5 простых шагов:

## Шаг 1. Создайте бесплатный проект Firebase
1. Откройте [Firebase Console](https://console.firebase.google.com/) и войдите через Google-аккаунт.
2. Нажмите **«Добавить проект» (Add project)** -> введите название, например `ar-chess-3d` -> **Создать проект** (Google Analytics можно отключить).

## Шаг 2. Включите Realtime Database
1. В левом меню выберите **Сборка (Build) -> Realtime Database**.
2. Нажмите **«Создать базу данных» (Create Database)**.
3. Выберите любой ближайший регион (например, `europe-west1` или `us-central1`).
4. На шаге правил выберите **«Начать в тестовом режиме» (Start in test mode)** -> **Включить (Enable)**.

## Шаг 3. Проверьте правила доступа (Rules)
Перейдите во вкладку **Rules (Правила)** и убедитесь, что там указано:
```json
{
  "rules": {
    "games": {
      "$roomId": {
        ".read": true,
        ".write": true
      }
    }
  }
}
```
Нажмите **Опубликовать (Publish)**.

## Шаг 4. Скопируйте URL базы данных
Во вкладке **Data (Данные)** в верхней части страницы скопируйте ссылку вида:
```
https://ar-chess-3d-default-rtdb.europe-west1.firebasedatabase.app
```
*(или `https://ar-chess-3d-default-rtdb.firebaseio.com`)*

## Шаг 5. Введите URL в приложении (на обоих телефонах)
1. Установите `ARChess.apk` на Android (и/или IPA на iPhone).
2. Нажмите кнопку **«Firebase»** на стартовом экране (или в нижней панели во время игры).
3. Вставьте скопированный **URL** и оставьте одинаковое название комнаты (например, `chess_match_1`).
4. Нажмите **«ПОДКЛЮЧИТЬ FIREBASE»**.
5. Игрок 1 выбирает **«ИГРАТЬ ЗА БЕЛЫХ»**, Игрок 2 выбирает **«ИГРАТЬ ЗА ЧЕРНЫХ»** — оба наводят камеру на одну AR-метку (`AR_Chess_Marker`) и играют в 3D в реальном времени!

> **Совет:** Если вы хотите, чтобы URL Firebase был **вшит сразу внутрь APK** (и не нужно было вводить его вручную), впишите ваш URL в файл:
> `UnityProject/Assets/Resources/firebase_config.json`
> и запустите `build_apk.bat` — соберется новый APK с уже подключенным Firebase!

## Структура данных в Firebase
Приложение автоматически создает и обновляет узел `/games/{roomId}`:
```json
{
  "board64": "RNBQKBNRPPPPPPPP................................pppppppprnbqkbnr",
  "turn": "white",
  "castling": "KQkq",
  "enPassant": "--",
  "moveNumber": 1,
  "lastFrom": "--",
  "lastTo": "--",
  "lastNotation": "",
  "whitePlayerId": "and_a1b2c3d4",
  "blackPlayerId": "ios_e5f6g7h8",
  "version": 3,
  "updatedAt": 1766170000000
}
```
- **Максимум 2 игрока в комнате:** слоты `whitePlayerId` и `blackPlayerId` не дают третьему игроку занять уже занятую сторону (при необходимости их можно очистить кнопкой **«Сбросить слоты»**).
