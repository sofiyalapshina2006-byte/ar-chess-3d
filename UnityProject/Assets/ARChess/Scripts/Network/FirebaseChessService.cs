using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using ARChess.Core;

namespace ARChess.Network
{
    /// <summary>
    /// Cross-platform (Android APK + iOS IPA + Editor) Firebase Realtime Database
    /// synchronization service using UnityWebRequest REST API.
    /// Automatically falls back to Local Demo Mode when no Firebase URL is configured.
    /// </summary>
    public class FirebaseChessService : MonoBehaviour
    {
        private const string PrefUrlKey = "ARChess_FirebaseUrl";
        private const string PrefRoomKey = "ARChess_RoomId";
        private const string PrefPlayerIdKey = "ARChess_LocalPlayerId";

        public string DatabaseUrl { get; private set; } = "";
        public string RoomId { get; private set; } = "chess_match_1";
        public string LocalPlayerId { get; private set; } = "";
        public float PollInterval { get; private set; } = 0.65f;

        public bool IsFirebaseEnabled => !string.IsNullOrEmpty(DatabaseUrl);
        public bool IsConnected { get; private set; }
        public string StatusMessage { get; private set; } = "Демо-режим (локально)";

        public FirebaseGameStateDto LatestState { get; private set; }

        public event Action<FirebaseGameStateDto, bool> OnStateReceived;
        public event Action<bool, string> OnConnectionStatusChanged;

        private Coroutine _pollCoroutine;
        private bool _isRequestInFlight;
        private int _lastAppliedVersion = -1;

        private void Awake()
        {
            LoadLocalPlayerId();
            LoadConfiguration();
            LatestState = FirebaseGameStateDto.CreateInitial();
        }

        private void LoadLocalPlayerId()
        {
            LocalPlayerId = PlayerPrefs.GetString(PrefPlayerIdKey, "");
            if (string.IsNullOrEmpty(LocalPlayerId))
            {
                string platformTag = Application.platform == RuntimePlatform.IPhonePlayer ? "ios"
                    : Application.platform == RuntimePlatform.Android ? "and" : "dev";
                LocalPlayerId = $"{platformTag}_{Guid.NewGuid().ToString("N").Substring(0, 8)}";
                PlayerPrefs.SetString(PrefPlayerIdKey, LocalPlayerId);
                PlayerPrefs.Save();
            }
        }

        private void LoadConfiguration()
        {
            string defaultUrl = "";
            string defaultRoom = "chess_match_1";

            var configAsset = Resources.Load<TextAsset>("firebase_config");
            if (configAsset != null && !string.IsNullOrEmpty(configAsset.text))
            {
                try
                {
                    var cfg = JsonUtility.FromJson<FirebaseConfigData>(configAsset.text);
                    if (cfg != null)
                    {
                        defaultUrl = SanitizeUrl(cfg.databaseUrl);
                        if (!string.IsNullOrWhiteSpace(cfg.roomId)) defaultRoom = SanitizeRoomId(cfg.roomId);
                        if (cfg.pollIntervalSeconds >= 0.3f) PollInterval = cfg.pollIntervalSeconds;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[Firebase] Failed to parse firebase_config.json: {ex.Message}");
                }
            }

            string savedUrl = PlayerPrefs.GetString(PrefUrlKey, "");
            string savedRoom = PlayerPrefs.GetString(PrefRoomKey, "");

            DatabaseUrl = !string.IsNullOrWhiteSpace(savedUrl) ? SanitizeUrl(savedUrl) : defaultUrl;
            RoomId = !string.IsNullOrWhiteSpace(savedRoom) ? SanitizeRoomId(savedRoom) : defaultRoom;

            UpdateStatus(false, IsFirebaseEnabled ? "Подключение к Firebase..." : "Демо-режим (без Firebase)");
        }

        public void StartSync()
        {
            StopSync();
            if (IsFirebaseEnabled)
            {
                _lastAppliedVersion = -1;
                _pollCoroutine = StartCoroutine(PollLoop());
            }
            else
            {
                UpdateStatus(false, "Демо-режим (локально)");
                OnStateReceived?.Invoke(LatestState, true);
            }
        }

        public void StopSync()
        {
            if (_pollCoroutine != null)
            {
                StopCoroutine(_pollCoroutine);
                _pollCoroutine = null;
            }
        }

        public void Configure(string url, string roomId, Action<bool, string> onTested = null)
        {
            string cleanUrl = SanitizeUrl(url);
            string cleanRoom = SanitizeRoomId(roomId);

            DatabaseUrl = cleanUrl;
            RoomId = cleanRoom;

            PlayerPrefs.SetString(PrefUrlKey, DatabaseUrl);
            PlayerPrefs.SetString(PrefRoomKey, RoomId);
            PlayerPrefs.Save();

            _lastAppliedVersion = -1;

            if (!IsFirebaseEnabled)
            {
                StopSync();
                LatestState = FirebaseGameStateDto.CreateInitial();
                UpdateStatus(false, "Демо-режим (локально)");
                OnStateReceived?.Invoke(LatestState, true);
                onTested?.Invoke(true, "Переключено в локальный демо-режим.");
                return;
            }

            StartCoroutine(TestAndInitRoomRoutine(onTested));
        }

        public void ClaimSide(PieceColor side, bool forceOverride, Action<bool, string> callback)
        {
            if (side == PieceColor.None)
            {
                callback?.Invoke(false, "Выберите Белых или Черных.");
                return;
            }

            if (!IsFirebaseEnabled)
            {
                if (side == PieceColor.White) LatestState.whitePlayerId = LocalPlayerId;
                else LatestState.blackPlayerId = LocalPlayerId;
                OnStateReceived?.Invoke(LatestState, false);
                callback?.Invoke(true, side == PieceColor.White ? "Вы играете за Белых (Демо)" : "Вы играете за Черных (Демо)");
                return;
            }

            StartCoroutine(ClaimSideRoutine(side, forceOverride, callback));
        }

        public void PushBoardState(ChessEngine engine, Action<bool> onComplete = null)
        {
            int nextVersion = (LatestState?.version ?? 0) + 1;
            string wId = LatestState?.whitePlayerId ?? "";
            string bId = LatestState?.blackPlayerId ?? "";
            var dto = FirebaseGameStateDto.FromEngine(engine, wId, bId, nextVersion);

            LatestState = dto;
            _lastAppliedVersion = dto.version;

            if (!IsFirebaseEnabled)
            {
                onComplete?.Invoke(true);
                return;
            }

            StartCoroutine(PutStateRoutine(dto, onComplete));
        }

        public void ResetRoomGame(bool clearPlayerSlots, Action<bool> onComplete = null)
        {
            string wId = clearPlayerSlots ? "" : (LatestState?.whitePlayerId ?? "");
            string bId = clearPlayerSlots ? "" : (LatestState?.blackPlayerId ?? "");
            var fresh = FirebaseGameStateDto.CreateInitial(wId, bId);
            fresh.version = (LatestState?.version ?? 0) + 1;

            LatestState = fresh;
            _lastAppliedVersion = fresh.version;

            if (!IsFirebaseEnabled)
            {
                OnStateReceived?.Invoke(fresh, true);
                onComplete?.Invoke(true);
                return;
            }

            StartCoroutine(PutStateRoutine(fresh, ok =>
            {
                if (ok) OnStateReceived?.Invoke(fresh, true);
                onComplete?.Invoke(ok);
            }));
        }

        private string GetGameEndpoint() => $"{DatabaseUrl}/games/{RoomId}.json";

        private IEnumerator TestAndInitRoomRoutine(Action<bool, string> onTested)
        {
            StopSync();
            UpdateStatus(false, "Проверка Firebase...");

            using (var req = UnityWebRequest.Get(GetGameEndpoint()))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    string err = $"Ошибка Firebase: {req.error}";
                    UpdateStatus(false, err);
                    onTested?.Invoke(false, err + "\nПроверьте URL и Rules (.read/.write = true).");
                    yield break;
                }

                string json = req.downloadHandler.text?.Trim();
                if (string.IsNullOrEmpty(json) || json == "null")
                {
                    // Initialize new room in Firebase
                    var initial = FirebaseGameStateDto.CreateInitial();
                    bool created = false;
                    yield return PutStateRoutine(initial, ok => created = ok);
                    if (!created)
                    {
                        UpdateStatus(false, "Нет прав записи в Firebase");
                        onTested?.Invoke(false, "Подключение есть, но запись запрещена! Включите Rules: .read=true, .write=true.");
                        yield break;
                    }
                    LatestState = initial;
                }
                else
                {
                    var parsed = JsonUtility.FromJson<FirebaseGameStateDto>(json);
                    if (parsed != null && !string.IsNullOrEmpty(parsed.board64))
                    {
                        LatestState = parsed;
                    }
                }

                _lastAppliedVersion = LatestState.version;
                UpdateStatus(true, $"Firebase Online • {RoomId}");
                OnStateReceived?.Invoke(LatestState, true);
                onTested?.Invoke(true, $"Успешно подключено к комнате '{RoomId}'!");
                _pollCoroutine = StartCoroutine(PollLoop());
            }
        }

        private IEnumerator ClaimSideRoutine(PieceColor side, bool forceOverride, Action<bool, string> callback)
        {
            // Fetch fresh room state first so two phones don't overwrite each other
            using (var getReq = UnityWebRequest.Get(GetGameEndpoint()))
            {
                getReq.timeout = 8;
                yield return getReq.SendWebRequest();
                if (getReq.result != UnityWebRequest.Result.Success)
                {
                    callback?.Invoke(false, $"Нет связи с Firebase: {getReq.error}");
                    yield break;
                }

                string json = getReq.downloadHandler.text?.Trim();
                FirebaseGameStateDto state = (string.IsNullOrEmpty(json) || json == "null")
                    ? FirebaseGameStateDto.CreateInitial()
                    : JsonUtility.FromJson<FirebaseGameStateDto>(json);

                if (state == null || string.IsNullOrEmpty(state.board64))
                    state = FirebaseGameStateDto.CreateInitial();

                bool takenByOther = false;
                if (side == PieceColor.White)
                {
                    takenByOther = !string.IsNullOrEmpty(state.whitePlayerId) && state.whitePlayerId != LocalPlayerId;
                }
                else
                {
                    takenByOther = !string.IsNullOrEmpty(state.blackPlayerId) && state.blackPlayerId != LocalPlayerId;
                }

                if (takenByOther && !forceOverride)
                {
                    string sideName = side == PieceColor.White ? "Белые" : "Черные";
                    callback?.Invoke(false, $"Сторона «{sideName}» уже занята другим игроком! Выберите свободную сторону или сбросьте комнату.");
                    yield break;
                }

                // Release opposite slot if this same device was previously holding it
                if (side == PieceColor.White)
                {
                    state.whitePlayerId = LocalPlayerId;
                    if (state.blackPlayerId == LocalPlayerId) state.blackPlayerId = "";
                }
                else
                {
                    state.blackPlayerId = LocalPlayerId;
                    if (state.whitePlayerId == LocalPlayerId) state.whitePlayerId = "";
                }

                state.version = Math.Max(1, state.version + 1);
                state.updatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                bool saved = false;
                yield return PutStateRoutine(state, ok => saved = ok);
                if (!saved)
                {
                    callback?.Invoke(false, "Не удалось сохранить выбор в Firebase.");
                    yield break;
                }

                LatestState = state;
                _lastAppliedVersion = state.version;
                OnStateReceived?.Invoke(state, true);
                callback?.Invoke(true, side == PieceColor.White ? "Вы играете за Белых!" : "Вы играете за Черных!");
            }
        }

        private IEnumerator PollLoop()
        {
            var wait = new WaitForSeconds(PollInterval);
            while (IsFirebaseEnabled)
            {
                if (!_isRequestInFlight)
                {
                    yield return FetchStateRoutine();
                }
                yield return wait;
            }
        }

        private IEnumerator FetchStateRoutine()
        {
            _isRequestInFlight = true;
            using (var req = UnityWebRequest.Get(GetGameEndpoint()))
            {
                req.timeout = 6;
                yield return req.SendWebRequest();

                if (req.result == UnityWebRequest.Result.Success)
                {
                    if (!IsConnected)
                    {
                        UpdateStatus(true, $"Firebase Online • {RoomId}");
                    }

                    string json = req.downloadHandler.text?.Trim();
                    if (string.IsNullOrEmpty(json) || json == "null")
                    {
                        var initial = FirebaseGameStateDto.CreateInitial();
                        yield return PutStateRoutine(initial, null);
                    }
                    else
                    {
                        var dto = JsonUtility.FromJson<FirebaseGameStateDto>(json);
                        if (dto != null && !string.IsNullOrEmpty(dto.board64))
                        {
                            bool changed = dto.version != _lastAppliedVersion ||
                                           LatestState == null ||
                                           dto.board64 != LatestState.board64 ||
                                           dto.whitePlayerId != LatestState.whitePlayerId ||
                                           dto.blackPlayerId != LatestState.blackPlayerId;

                            LatestState = dto;
                            if (changed)
                            {
                                _lastAppliedVersion = dto.version;
                                OnStateReceived?.Invoke(dto, false);
                            }
                        }
                    }
                }
                else
                {
                    UpdateStatus(false, "Ожидание сети Firebase...");
                }
            }
            _isRequestInFlight = false;
        }

        private IEnumerator PutStateRoutine(FirebaseGameStateDto dto, Action<bool> onComplete)
        {
            string json = JsonUtility.ToJson(dto);
            byte[] bodyRaw = Encoding.UTF8.GetBytes(json);

            using (var req = new UnityWebRequest(GetGameEndpoint(), UnityWebRequest.kHttpVerbPUT))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyRaw);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 8;

                yield return req.SendWebRequest();
                bool ok = req.result == UnityWebRequest.Result.Success;
                if (!ok)
                {
                    Debug.LogWarning($"[Firebase] PUT failed: {req.error} | {req.downloadHandler.text}");
                    UpdateStatus(false, "Ошибка записи Firebase");
                }
                else if (!IsConnected)
                {
                    UpdateStatus(true, $"Firebase Online • {RoomId}");
                }
                onComplete?.Invoke(ok);
            }
        }

        private void UpdateStatus(bool connected, string message)
        {
            IsConnected = connected;
            StatusMessage = message;
            OnConnectionStatusChanged?.Invoke(connected, message);
        }

        public static string SanitizeUrl(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim();
            while (s.EndsWith("/")) s = s.Substring(0, s.Length - 1);
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                s = "https://" + s;
            }
            return s;
        }

        public static string SanitizeRoomId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "chess_match_1";
            var sb = new StringBuilder();
            foreach (char ch in raw.Trim())
            {
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') sb.Append(ch);
            }
            return sb.Length > 0 ? sb.ToString() : "chess_match_1";
        }
    }
}
