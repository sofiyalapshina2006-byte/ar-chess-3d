# Архитектура проекта AR Chess 3D

Проект построен по модульной слоистой архитектуре (Clean Separation of Concerns), чтобы игровая логика, сетевая синхронизация Firebase, AR-трекинг, 3D-рендеринг, медиа и UI не зависели друг от друга напрямую и работали одинаково на **Android (APK)** и **iOS (IPA)**.

## Структура папок

```text
HACKATON/
├── AR_Chess_Marker/                       # Отдельная папка с AR-меткой
│   ├── AR_Chess_Marker.png                # 1024x1024 высококонтрастная AR-метка (2500+ keypoints)
│   ├── AR_Chess_Marker_A4_Print.png       # Лист A4 (300 DPI) для печати метки 15×15 см
│   └── MARKER_INSTRUCTIONS.md             # Инструкция по использованию метки
│
└── AR_Chess_Project/                      # Отдельная папка проекта
    ├── Build/
    │   └── ARChess.apk                    # Готовый установочный Android APK
    ├── Docs/
    │   ├── ARCHITECTURE.md                # Документация архитектуры
    │   ├── FIREBASE_SETUP.md              # Инструкция настройки Firebase за 2 минуты
    │   └── IOS_IPA_BUILD_GUIDE.md         # Руководство сборки IPA для iPhone
    ├── Tools/
    │   └── generate_assets.py             # Генератор AR-метки, 3D моделей .obj, видео .mp4 и звуков .wav
    ├── build_apk.bat                      # Скрипт пересборки APK в один клик
    ├── README.md                          # Главная документация проекта
    └── UnityProject/                      # Unity 6000.0.84f1 (AR Foundation + ARCore + ARKit)
        ├── Packages/manifest.json
        └── Assets/
            ├── Resources/firebase_config.json
            └── ARChess/
                ├── Audio/                 # move, capture, select, check, victory (.wav)
                ├── Markers/               # AR_Chess_Marker.png + XRReferenceImageLibrary.asset
                ├── Models/                # 3D Стаунтон-фигуры (King, Queen, Rook, Bishop, Knight, Pawn .obj)
                ├── Scenes/                # MainARChess.unity
                ├── Video/                 # Встроенное видео ARChessIntro.mp4 (H.264 для Android/iOS)
                └── Scripts/
                    ├── Core/              # ChessTypes.cs, ChessEngine.cs (полные правила FIDE)
                    ├── Network/           # FirebaseModels.cs, FirebaseChessService.cs (RTDB REST sync)
                    ├── AR/                # ARBoardAnchorController.cs (ARTrackedImageManager + Lock/Demo)
                    ├── Board3D/           # ChessTileView.cs, ChessPieceView.cs, ChessBoard3DController.cs
                    ├── Media/             # ARVideoController.cs (3D AR экран + UI модалка), ChessAudioManager.cs
                    ├── UI/                # ChessHUDController.cs (кнопки, выбор стороны, настройки, видео)
                    ├── App/               # ARChessGameManager.cs (главный оркестратор)
                    └── Editor/            # ARChessProjectBuilder.cs (автосборка сцены, XR, APK и iOS)
```

## Поток данных (Data Flow)
1. **AR Layer (`ARBoardAnchorController`)** распознает `AR_Chess_Marker` через `ARTrackedImageManager` (ARCore / ARKit) и плавно привязывает `BoardAnchor` в мировых координатах.
2. **UI Layer (`ChessHUDController`)** дает игроку выбрать сторону (**Белые** или **Черные**), управлять 3D-доской, смотреть встроенное **видео** и настраивать **Firebase**.
3. **Network Layer (`FirebaseChessService`)** резервирует один из 2 слотов (`whitePlayerId` / `blackPlayerId`), сохраняет состояние доски (`board64`, чей ход, рокировки, взятие на проходе, последний ход) в Firebase Realtime Database и опрашивает обновления в реальном времени.
4. **Core Layer (`ChessEngine`)** проверяет допустимость каждого хода, шах, мат, пат, рокировку, взятие на проходе и превращение пешки.
5. **3D & Media Layer (`ChessBoard3DController`, `ARVideoController`, `ChessAudioManager`)** отрисовывает 3D доску, 32 скульптурные 3D фигуры, анимации ходов, эффекты взятия, 3D видео-экран рядом с доской и звуковые эффекты.
