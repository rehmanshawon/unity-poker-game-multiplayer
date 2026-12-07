using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Responsive 1920x1080 (Match 0.5) Lobby & 4-Seat 3-Card Teen Patti Table UI.
/// Uses existing Resources/Sprites/Cards/*, CardBack, DealerCutOut, EmptySeat, and CardDealSound.
/// </summary>
public class TeenPattiUIManager : MonoBehaviour
{
    private readonly Dictionary<int, Sprite> cardSpriteCache = new Dictionary<int, Sprite>();
    private Sprite cardBackSprite;
    private Sprite dealerSprite;
    private Sprite emptySeatSprite;
    private AudioSource audioSource;
    private AudioClip dealClip;
    private TMP_FontAsset font;

    private const string SessionTokenKey = "TP_SessionToken";
    private const string SessionEmailKey = "TP_SessionEmail";
    private const string SessionNameKey = "TP_SessionName";
    private const string SessionExpiryKey = "TP_SessionExpiryMs";

    [Serializable]
    private class MagicLinkResponse
    {
        public bool ok;
        public bool emailSent;
        public string devMagicLink;
        public string token;
        public string message;
        public string error;
    }

    [Serializable]
    private class VerifyResponse
    {
        public bool ok;
        public string sessionToken;
        public string email;
        public string playerName;
        public long expiresAt;
        public string error;
    }

    [Serializable]
    private class SessionCheckResponse
    {
        public bool valid;
        public string email;
        public string playerName;
        public long expiresAt;
    }

    // Auth Panel (Passwordless Email Magic Link)
    private GameObject authPanel;
    private TMP_InputField emailInput;
    private TextMeshProUGUI authStatusText;
    private Button sendLinkBtn;
    private Button devLoginBtn;
    private string pendingDevToken;

    // Lobby UI
    private GameObject lobbyPanel;
    private TMP_InputField nameInput;
    private TMP_InputField serverUrlInput;
    private TextMeshProUGUI lobbyStatusText;
    private Button startNowButton;

    // Table UI
    private GameObject tablePanel;
    private TextMeshProUGUI modeBadgeText;
    private TextMeshProUGUI potText;
    private TextMeshProUGUI stakeText;
    private TextMeshProUGUI statusBannerText;
    private TextMeshProUGUI toastText;
    private TextMeshProUGUI myHandRankText;

    private Button seeCardsBtn;
    private Button chaalBtn;
    private TextMeshProUGUI chaalLabel;
    private Button raiseBtn;
    private Button packBtn;
    private Button showBtn;
    private Button nextRoundBtn;
    private Button refillBtn;

    private readonly SeatSlotUI[] seatSlots = new SeatSlotUI[4];
    private ITeenPattiGameController activeController;
    private Coroutine toastCoroutine;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void EnsureTeenPattiLoaded()
    {
        if (FindAnyObjectByType<TeenPattiUIManager>() == null)
        {
            GameObject obj = new GameObject("TeenPattiUIManager");
            obj.AddComponent<TeenPattiUIManager>();
            SocketIOManager.EnsureExists();
        }
    }

    private sealed class SeatSlotUI
    {
        public GameObject Root;
        public Image Border;
        public Image Avatar;
        public TextMeshProUGUI NameText;
        public TextMeshProUGUI TagText;
        public TextMeshProUGUI ChipsText;
        public TextMeshProUGUI StatusBadge;
        public Image[] CardImages = new Image[3];
    }

    void Awake()
    {
        LoadAssets();
        EnsureEventSystem();
        BuildUI();
        StartCoroutine(InitializeAuthSessionRoutine());
    }

    private void LoadAssets()
    {
        cardBackSprite = Resources.Load<Sprite>("Sprites/CardBack");
        dealerSprite = Resources.Load<Sprite>("Images/DealerCutOut");
        emptySeatSprite = Resources.Load<Sprite>("Images/EmptySeat");
        dealClip = Resources.Load<AudioClip>("Sounds/CardDealSound");
        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;

        for (int s = 1; s <= 4; s++)
        {
            for (int r = 2; r <= 14; r++)
            {
                int code = s * 100 + r;
                Sprite sp = Resources.Load<Sprite>($"Sprites/Cards/{code}");
                if (sp != null) cardSpriteCache[code] = sp;
            }
        }
    }

    public void ShowLobby()
    {
        if (activeController != null)
        {
            activeController.LeaveTable();
            activeController = null;
        }

        if (authPanel != null) authPanel.SetActive(false);
        if (lobbyPanel != null) lobbyPanel.SetActive(true);
        if (tablePanel != null) tablePanel.SetActive(false);
        if (startNowButton != null) startNowButton.gameObject.SetActive(false);
        if (lobbyStatusText != null) lobbyStatusText.text = "Choose a mode to deal 3-Card Indian Poker (Teen Patti).";
    }

    public void ShowLobbyStatus(string msg)
    {
        if (lobbyStatusText != null) lobbyStatusText.text = msg;
    }

    public void SwitchToLocalFallback(string toastMsg)
    {
        ShowToast(toastMsg);
        StartLocalAIMode();
    }

    public void ShowToast(string msg)
    {
        if (toastText == null) return;
        if (toastCoroutine != null) StopCoroutine(toastCoroutine);
        toastCoroutine = StartCoroutine(ToastRoutine(msg));
    }

    private IEnumerator ToastRoutine(string msg)
    {
        toastText.text = msg;
        toastText.gameObject.SetActive(true);
        yield return new WaitForSecondsRealtime(2.4f);
        if (toastText != null) toastText.gameObject.SetActive(false);
    }

    private void StartLocalAIMode()
    {
        if (activeController != null) activeController.LeaveTable();

        LocalTeenPattiController local = gameObject.AddComponent<LocalTeenPattiController>();
        activeController = local;
        lobbyPanel.SetActive(false);
        tablePanel.SetActive(true);
        modeBadgeText.text = "SOLO VS AI";
        if (dealClip != null) audioSource.PlayOneShot(dealClip);
        local.Initialize(this, GetEnteredPlayerName());
    }

    private void StartMultiplayerMode()
    {
        if (activeController != null) activeController.LeaveTable();

        MultiplayerTeenPattiController mp = gameObject.AddComponent<MultiplayerTeenPattiController>();
        activeController = mp;
        string url = serverUrlInput != null && !string.IsNullOrWhiteSpace(serverUrlInput.text)
            ? serverUrlInput.text.Trim()
            : "https://games.industriallogicmagic.com";

        mp.Initialize(this, url, GetEnteredPlayerName());
    }

    private string GetEnteredPlayerName()
    {
        string raw = nameInput != null ? nameInput.text.Trim() : "";
        return string.IsNullOrEmpty(raw) ? $"Player_{UnityEngine.Random.Range(1000, 9999)}" : raw;
    }

    private string GetServerBaseUrl()
    {
        return serverUrlInput != null && !string.IsNullOrWhiteSpace(serverUrlInput.text)
            ? serverUrlInput.text.Trim().TrimEnd('/')
            : "https://games.industriallogicmagic.com";
    }

    private IEnumerator InitializeAuthSessionRoutine()
    {
        string urlToken = ExtractQueryParam(Application.absoluteURL, "token");
        if (!string.IsNullOrEmpty(urlToken))
        {
            ShowAuthPanel("Verifying magic login link...");
            yield return StartCoroutine(VerifyMagicTokenRoutine(urlToken));
            yield break;
        }

        string savedToken = PlayerPrefs.GetString(SessionTokenKey, "");
        string savedExpiryStr = PlayerPrefs.GetString(SessionExpiryKey, "0");
        long.TryParse(savedExpiryStr, out long savedExpiryMs);
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        if (!string.IsNullOrEmpty(savedToken) && savedExpiryMs > nowMs)
        {
            string savedName = PlayerPrefs.GetString(SessionNameKey, "");
            if (nameInput != null && !string.IsNullOrEmpty(savedName))
            {
                nameInput.text = savedName;
            }
            ShowLobby();
            yield break;
        }

        ShowAuthPanel("Enter your email to receive a passwordless login link (8-hour session).");
    }

    private void ShowAuthPanel(string statusMessage)
    {
        if (activeController != null)
        {
            activeController.LeaveTable();
            activeController = null;
        }
        if (authPanel != null) authPanel.SetActive(true);
        if (lobbyPanel != null) lobbyPanel.SetActive(false);
        if (tablePanel != null) tablePanel.SetActive(false);
        if (devLoginBtn != null) devLoginBtn.gameObject.SetActive(false);
        if (authStatusText != null) authStatusText.text = statusMessage;
    }

    private void OnSendMagicLinkClicked()
    {
        string email = emailInput != null ? emailInput.text.Trim() : "";
        if (string.IsNullOrEmpty(email) || !email.Contains("@"))
        {
            if (authStatusText != null) authStatusText.text = "Please enter a valid email address.";
            return;
        }

        StartCoroutine(RequestMagicLinkRoutine(email));
    }

    private IEnumerator RequestMagicLinkRoutine(string email)
    {
        if (sendLinkBtn != null) sendLinkBtn.interactable = false;
        if (authStatusText != null) authStatusText.text = "Sending login link...";

        string endpoint = $"{GetServerBaseUrl()}/teen-patti-api/auth/magic-link";
        string body = $"{{\"email\":\"{email.Replace("\"", "")}\"}}";

        using (UnityWebRequest req = new UnityWebRequest(endpoint, "POST"))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            req.uploadHandler = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            yield return req.SendWebRequest();

            if (sendLinkBtn != null) sendLinkBtn.interactable = true;

            if (req.result == UnityWebRequest.Result.Success)
            {
                MagicLinkResponse res = JsonUtility.FromJson<MagicLinkResponse>(req.downloadHandler.text);
                if (res != null && res.ok)
                {
                    if (res.emailSent)
                    {
                        authStatusText.text = $"Login link sent to {email}! Check your inbox (valid 15 min).";
                    }
                    else if (!string.IsNullOrEmpty(res.token))
                    {
                        pendingDevToken = res.token;
                        authStatusText.text = "Link generated! Click below to enter Lobby (SMTP not set on server yet).";
                        if (devLoginBtn != null) devLoginBtn.gameObject.SetActive(true);
                    }
                    yield break;
                }
            }

            if (authStatusText != null)
            {
                authStatusText.text = "Could not reach auth server. Try again or check connection.";
            }
        }
    }

    private IEnumerator VerifyMagicTokenRoutine(string token)
    {
        string endpoint = $"{GetServerBaseUrl()}/teen-patti-api/auth/verify";
        string body = $"{{\"token\":\"{token.Replace("\"", "")}\"}}";

        using (UnityWebRequest req = new UnityWebRequest(endpoint, "POST"))
        {
            byte[] bytes = Encoding.UTF8.GetBytes(body);
            req.uploadHandler = new UploadHandlerRaw(bytes);
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                VerifyResponse res = JsonUtility.FromJson<VerifyResponse>(req.downloadHandler.text);
                if (res != null && res.ok && !string.IsNullOrEmpty(res.sessionToken))
                {
                    PlayerPrefs.SetString(SessionTokenKey, res.sessionToken);
                    PlayerPrefs.SetString(SessionEmailKey, res.email);
                    PlayerPrefs.SetString(SessionNameKey, res.playerName);
                    PlayerPrefs.SetString(SessionExpiryKey, res.expiresAt.ToString());
                    PlayerPrefs.Save();

                    if (nameInput != null && !string.IsNullOrEmpty(res.playerName))
                    {
                        nameInput.text = res.playerName;
                    }

                    ShowLobby();
                    ShowToast($"Logged in as {res.email} (8h session)");
                    yield break;
                }
            }

            ShowAuthPanel("Login link expired or invalid. Request a new link below.");
        }
    }

    private void Logout()
    {
        PlayerPrefs.DeleteKey(SessionTokenKey);
        PlayerPrefs.DeleteKey(SessionEmailKey);
        PlayerPrefs.DeleteKey(SessionNameKey);
        PlayerPrefs.DeleteKey(SessionExpiryKey);
        PlayerPrefs.Save();
        ShowAuthPanel("Signed out. Enter your email to receive a new login link.");
    }

    private static string ExtractQueryParam(string url, string key)
    {
        if (string.IsNullOrEmpty(url)) return "";
        int qIdx = url.IndexOf('?');
        if (qIdx < 0) return "";
        string query = url.Substring(qIdx + 1);
        foreach (string pair in query.Split('&'))
        {
            string[] kv = pair.Split('=');
            if (kv.Length == 2 && kv[0] == key)
            {
                return Uri.UnescapeDataString(kv[1]);
            }
        }
        return "";
    }

    public void RenderRoom(RoomState state, bool revealAll, int[] localCards, string localRank)
    {
        if (state == null) return;

        if (state.phase == "lobby")
        {
            lobbyPanel.SetActive(true);
            tablePanel.SetActive(false);
            if (startNowButton != null) startNowButton.gameObject.SetActive(true);
            ShowLobbyStatus(state.message);
            return;
        }

        lobbyPanel.SetActive(false);
        tablePanel.SetActive(true);
        modeBadgeText.text = activeController != null && activeController.IsMultiplayer ? "MULTIPLAYER + AI" : "SOLO VS AI";
        potText.text = $"POT: ${state.pot}";
        stakeText.text = $"BLIND STAKE: ${state.currentStake}";
        statusBannerText.text = state.message;

        int localSeatIdx = activeController != null ? activeController.LocalSeatIndex : 0;
        int activeCount = 0;

        for (int i = 0; i < 4; i++)
        {
            SeatSlotUI slot = seatSlots[i];
            SeatState seat = (state.seats != null && i < state.seats.Length) ? state.seats[i] : null;
            if (seat == null || !seat.isOccupied)
            {
                slot.Root.SetActive(false);
                continue;
            }

            slot.Root.SetActive(true);
            if (!seat.hasPacked) activeCount++;

            bool isTurn = state.phase == "playing" && state.activeTurnSeat == seat.seatIndex;
            bool isWinner = state.phase == "showdown" && state.winnerSeat == seat.seatIndex;

            slot.Border.color = isWinner
                ? new Color(1f, 0.84f, 0.22f, 1f)
                : (isTurn ? new Color(0.22f, 0.95f, 0.72f, 1f) : new Color(1f, 1f, 1f, 0.14f));

            slot.NameText.text = seat.seatIndex == localSeatIdx ? $"{seat.name} (YOU)" : seat.name;
            slot.TagText.text = seat.isAI ? "AI BOT" : "HUMAN";
            slot.TagText.color = seat.isAI ? new Color(0.65f, 0.82f, 1f, 1f) : new Color(0.45f, 0.96f, 0.65f, 1f);
            slot.ChipsText.text = $"${seat.chips}";

            if (seat.hasPacked)
            {
                slot.StatusBadge.text = "PACKED";
                slot.StatusBadge.color = new Color(1f, 0.42f, 0.42f, 1f);
            }
            else if (isWinner)
            {
                slot.StatusBadge.text = $"WINNER! {seat.handRank}";
                slot.StatusBadge.color = new Color(1f, 0.86f, 0.25f, 1f);
            }
            else
            {
                slot.StatusBadge.text = seat.isBlind ? "BLIND" : "SEEN";
                slot.StatusBadge.color = seat.isBlind ? new Color(0.95f, 0.75f, 0.25f, 1f) : new Color(0.35f, 0.92f, 1f, 1f);
            }

            // Cards for this seat
            int[] cardsToShow = null;
            if (revealAll && !seat.hasPacked && seat.cards != null && seat.cards.Length == 3)
            {
                cardsToShow = seat.cards;
            }
            else if (seat.seatIndex == localSeatIdx && !seat.isBlind && localCards != null && localCards.Length == 3)
            {
                cardsToShow = localCards;
            }

            for (int c = 0; c < 3; c++)
            {
                Image img = slot.CardImages[c];
                img.enabled = !seat.hasPacked;
                if (cardsToShow != null && cardSpriteCache.TryGetValue(cardsToShow[c], out Sprite face))
                {
                    img.sprite = face;
                }
                else
                {
                    img.sprite = cardBackSprite;
                }
            }
        }

        SeatState localSeat = (state.seats != null && localSeatIdx < state.seats.Length) ? state.seats[localSeatIdx] : null;
        bool isMyTurn = state.phase == "playing" && state.activeTurnSeat == localSeatIdx && localSeat != null && !localSeat.hasPacked;

        if (myHandRankText != null)
        {
            myHandRankText.text = !string.IsNullOrEmpty(localRank) ? $"YOUR HAND: {localRank}" : "";
        }

        if (seeCardsBtn != null)
        {
            seeCardsBtn.interactable = state.phase == "playing" && localSeat != null && localSeat.isBlind && !localSeat.hasPacked;
        }

        int chaalCost = (localSeat != null && !localSeat.isBlind) ? state.currentStake * 2 : state.currentStake;
        if (chaalLabel != null)
        {
            chaalLabel.text = (localSeat != null && localSeat.isBlind) ? $"Blind (${chaalCost})" : $"Chaal (${chaalCost})";
        }

        if (chaalBtn != null) chaalBtn.interactable = isMyTurn;
        if (raiseBtn != null) raiseBtn.interactable = isMyTurn && state.currentStake < 320;
        if (packBtn != null) packBtn.interactable = isMyTurn;
        if (showBtn != null) showBtn.interactable = isMyTurn && activeCount == 2;
        if (nextRoundBtn != null) nextRoundBtn.gameObject.SetActive(state.phase == "showdown");
        if (refillBtn != null) refillBtn.gameObject.SetActive(localSeat != null && localSeat.chips < 100);
    }

    private static void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        GameObject es = new GameObject("EventSystem");
        es.AddComponent<EventSystem>();
        es.AddComponent<StandaloneInputModule>();
    }

    private void BuildUI()
    {
        font = GetFallbackFont();

        GameObject canvasObj = new GameObject("TeenPattiCanvas");
        Canvas canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 50;

        CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        canvasObj.AddComponent<GraphicRaycaster>();
        Transform root = canvas.transform;

        // Background
        GameObject bg = CreatePanel("TableFeltBg", root, new Color(0.04f, 0.18f, 0.11f, 1f));
        StretchFull(bg.GetComponent<RectTransform>());

        // ---------------- PASSWORDLESS AUTH PANEL ----------------
        authPanel = CreatePanel("AuthPanel", root, new Color(0.03f, 0.09f, 0.07f, 0.98f));
        StretchFull(authPanel.GetComponent<RectTransform>());

        GameObject authCard = CreatePanel("AuthCard", authPanel.transform, new Color(0.07f, 0.20f, 0.14f, 0.98f));
        SetAnchors(authCard.GetComponent<RectTransform>(), 0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(740f, 480f));

        TextMeshProUGUI authTitle = CreateTMP("AuthTitle", authCard.transform, "TEEN PATTI POKER", 44, FontStyles.Bold, new Color(1f, 0.86f, 0.34f, 1f));
        SetAnchors(authTitle.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -32f), new Vector2(660f, 58f));
        authTitle.alignment = TextAlignmentOptions.Center;

        TextMeshProUGUI authSub = CreateTMP("AuthSub", authCard.transform, "Passwordless Email Login · 8-Hour Session", 22, FontStyles.Normal, new Color(0.76f, 0.94f, 0.86f, 1f));
        SetAnchors(authSub.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -92f), new Vector2(640f, 34f));
        authSub.alignment = TextAlignmentOptions.Center;

        emailInput = CreateInputField("EmailInput", authCard.transform, "Enter your email (e.g. you@example.com)...", "", new Vector2(0f, 32f), new Vector2(560f, 58f));

        authStatusText = CreateTMP("AuthStatus", authCard.transform, "", 20, FontStyles.Normal, new Color(0.92f, 0.96f, 0.94f, 1f));
        SetAnchors(authStatusText.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0f, -44f), new Vector2(640f, 54f));
        authStatusText.alignment = TextAlignmentOptions.Center;

        sendLinkBtn = CreateButton("SendMagicLinkBtn", authCard.transform, "Send Login Link", new Vector2(0f, 102f), new Vector2(280f, 56f),
            new Color(0.14f, 0.62f, 0.38f, 1f), OnSendMagicLinkClicked);

        devLoginBtn = CreateButton("DevMagicLoginBtn", authCard.transform, "Open Magic Link →", new Vector2(0f, 32f), new Vector2(280f, 52f),
            new Color(0.85f, 0.62f, 0.12f, 1f), () => StartCoroutine(VerifyMagicTokenRoutine(pendingDevToken)));
        devLoginBtn.gameObject.SetActive(false);

        // ---------------- LOBBY PANEL ----------------
        lobbyPanel = CreatePanel("LobbyPanel", root, new Color(0.03f, 0.09f, 0.07f, 0.96f));
        StretchFull(lobbyPanel.GetComponent<RectTransform>());

        GameObject lobbyCard = CreatePanel("LobbyCard", lobbyPanel.transform, new Color(0.07f, 0.20f, 0.14f, 0.98f));
        SetAnchors(lobbyCard.GetComponent<RectTransform>(), 0.5f, 0.5f, 0.5f, 0.5f, Vector2.zero, new Vector2(760f, 600f));

        TextMeshProUGUI title = CreateTMP("Title", lobbyCard.transform, "TEEN PATTI POKER", 48, FontStyles.Bold, new Color(1f, 0.86f, 0.34f, 1f));
        SetAnchors(title.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -34f), new Vector2(680f, 64f));
        title.alignment = TextAlignmentOptions.Center;

        TextMeshProUGUI sub = CreateTMP("Sub", lobbyCard.transform, "3-Card Indian Poker  ·  4-Seat Table", 22, FontStyles.Normal, new Color(0.76f, 0.94f, 0.86f, 1f));
        SetAnchors(sub.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -96f), new Vector2(640f, 34f));
        sub.alignment = TextAlignmentOptions.Center;

        nameInput = CreateInputField("PlayerNameInput", lobbyCard.transform, "Enter Your Name...", $"Player_{UnityEngine.Random.Range(1000, 9999)}", new Vector2(0f, 92f), new Vector2(540f, 54f));
        serverUrlInput = CreateInputField("ServerUrlInput", lobbyCard.transform, "Socket.IO Server URL...", "https://games.industriallogicmagic.com", new Vector2(0f, 22f), new Vector2(540f, 54f));

        lobbyStatusText = CreateTMP("LobbyStatus", lobbyCard.transform, "", 22, FontStyles.Normal, new Color(0.92f, 0.96f, 0.94f, 1f));
        SetAnchors(lobbyStatusText.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0f, -54f), new Vector2(680f, 56f));
        lobbyStatusText.alignment = TextAlignmentOptions.Center;

        CreateButton("PlayWithAIBtn", lobbyCard.transform, "Play with AI (Instant)", new Vector2(-155f, 112f), new Vector2(280f, 60f),
            new Color(0.14f, 0.62f, 0.38f, 1f), StartLocalAIMode);

        CreateButton("MultiplayerBtn", lobbyCard.transform, "Multiplayer (Real + AI)", new Vector2(155f, 112f), new Vector2(290f, 60f),
            new Color(0.16f, 0.44f, 0.68f, 1f), StartMultiplayerMode);

        startNowButton = CreateButton("StartNowBtn", lobbyCard.transform, "Start Now with AI →", new Vector2(0f, 34f), new Vector2(290f, 54f),
            new Color(0.85f, 0.62f, 0.12f, 1f), () => activeController?.StartNow());
        startNowButton.gameObject.SetActive(false);

        Button logoutBtn = CreateButton("LogoutBtn", lobbyCard.transform, "Sign Out", new Vector2(280f, 34f), new Vector2(130f, 44f),
            new Color(0.42f, 0.18f, 0.20f, 1f), Logout);

        // ---------------- TABLE PANEL ----------------
        tablePanel = CreatePanel("TablePanel", root, Color.clear);
        StretchFull(tablePanel.GetComponent<RectTransform>());

        // Top Bar
        GameObject topBar = CreatePanel("TopBar", tablePanel.transform, new Color(0.03f, 0.08f, 0.06f, 0.88f));
        RectTransform topRt = topBar.GetComponent<RectTransform>();
        topRt.anchorMin = new Vector2(0f, 1f);
        topRt.anchorMax = new Vector2(1f, 1f);
        topRt.pivot = new Vector2(0.5f, 1f);
        topRt.sizeDelta = new Vector2(0f, 76f);

        modeBadgeText = CreateTMP("ModeBadge", topBar.transform, "SOLO VS AI", 24, FontStyles.Bold, new Color(1f, 0.86f, 0.34f, 1f));
        SetAnchors(modeBadgeText.rectTransform, 0f, 0.5f, 0f, 0.5f, new Vector2(28f, 0f), new Vector2(320f, 44f));
        modeBadgeText.alignment = TextAlignmentOptions.MidlineLeft;

        potText = CreateTMP("PotText", topBar.transform, "POT: $80", 30, FontStyles.Bold, new Color(0.45f, 0.98f, 0.65f, 1f));
        SetAnchors(potText.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(-130f, 0f), new Vector2(240f, 46f));
        potText.alignment = TextAlignmentOptions.Center;

        stakeText = CreateTMP("StakeText", topBar.transform, "BLIND STAKE: $20", 24, FontStyles.Bold, Color.white);
        SetAnchors(stakeText.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(150f, 0f), new Vector2(300f, 44f));
        stakeText.alignment = TextAlignmentOptions.Center;

        Button leaveBtn = CreateButton("LeaveBtn", topBar.transform, "Leave Table", Vector2.zero, new Vector2(180f, 46f),
            new Color(0.58f, 0.20f, 0.22f, 1f), ShowLobby);
        RectTransform leaveRt = leaveBtn.GetComponent<RectTransform>();
        leaveRt.anchorMin = new Vector2(1f, 0.5f);
        leaveRt.anchorMax = new Vector2(1f, 0.5f);
        leaveRt.pivot = new Vector2(1f, 0.5f);
        leaveRt.anchoredPosition = new Vector2(-24f, 0f);

        // Center Table Felt Oval + Dealer + Status Banner
        GameObject felt = CreatePanel("CenterFelt", tablePanel.transform, new Color(0.06f, 0.28f, 0.16f, 0.95f));
        SetAnchors(felt.GetComponent<RectTransform>(), 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0f, 12f), new Vector2(1020f, 440f));

        if (dealerSprite != null)
        {
            GameObject dealerObj = new GameObject("Dealer", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            dealerObj.transform.SetParent(felt.transform, false);
            Image dImg = dealerObj.GetComponent<Image>();
            dImg.sprite = dealerSprite;
            dImg.preserveAspect = true;
            SetAnchors(dImg.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -14f), new Vector2(110f, 110f));
        }

        statusBannerText = CreateTMP("StatusBanner", felt.transform, "", 26, FontStyles.Bold, new Color(1f, 0.95f, 0.78f, 1f));
        SetAnchors(statusBannerText.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, new Vector2(0f, -10f), new Vector2(920f, 64f));
        statusBannerText.alignment = TextAlignmentOptions.Center;

        myHandRankText = CreateTMP("MyHandRank", felt.transform, "", 24, FontStyles.Bold, new Color(0.38f, 0.94f, 1f, 1f));
        SetAnchors(myHandRankText.rectTransform, 0.5f, 0f, 0.5f, 0f, new Vector2(0f, 24f), new Vector2(680f, 40f));
        myHandRankText.alignment = TextAlignmentOptions.Center;

        // 4 Seat Slots: Bottom (0 - Local), Left (1), Top (2), Right (3)
        Vector2[] seatPositions =
        {
            new Vector2(0f, -295f),
            new Vector2(-650f, 20f),
            new Vector2(0f, 305f),
            new Vector2(650f, 20f)
        };
        for (int i = 0; i < 4; i++)
        {
            seatSlots[i] = CreateSeatSlot(i, tablePanel.transform, seatPositions[i]);
        }

        // Bottom Action Bar
        GameObject actionBar = CreatePanel("ActionBar", tablePanel.transform, new Color(0.03f, 0.08f, 0.06f, 0.92f));
        RectTransform actRt = actionBar.GetComponent<RectTransform>();
        actRt.anchorMin = new Vector2(0f, 0f);
        actRt.anchorMax = new Vector2(1f, 0f);
        actRt.pivot = new Vector2(0.5f, 0f);
        actRt.sizeDelta = new Vector2(0f, 88f);

        seeCardsBtn = CreateButton("SeeCardsBtn", actionBar.transform, "See Cards", new Vector2(-430f, 16f), new Vector2(190f, 56f),
            new Color(0.18f, 0.48f, 0.72f, 1f), () => activeController?.SeeCards());

        chaalBtn = CreateButton("ChaalBtn", actionBar.transform, "Chaal ($40)", new Vector2(-215f, 16f), new Vector2(200f, 56f),
            new Color(0.14f, 0.62f, 0.38f, 1f), () => activeController?.PlaceBet(false));
        chaalLabel = chaalBtn.GetComponentInChildren<TextMeshProUGUI>();

        raiseBtn = CreateButton("RaiseBtn", actionBar.transform, "Raise (2x)", new Vector2(0f, 16f), new Vector2(190f, 56f),
            new Color(0.82f, 0.56f, 0.14f, 1f), () => activeController?.PlaceBet(true));

        packBtn = CreateButton("PackBtn", actionBar.transform, "Pack", new Vector2(210f, 16f), new Vector2(170f, 56f),
            new Color(0.64f, 0.22f, 0.24f, 1f), () => activeController?.PackFold());

        showBtn = CreateButton("ShowBtn", actionBar.transform, "Show", new Vector2(405f, 16f), new Vector2(170f, 56f),
            new Color(0.52f, 0.32f, 0.78f, 1f), () => activeController?.RequestShow());

        nextRoundBtn = CreateButton("NextRoundBtn", tablePanel.transform, "Deal Next Round →", new Vector2(0f, 112f), new Vector2(280f, 58f),
            new Color(0.16f, 0.66f, 0.42f, 1f), () => activeController?.NextRound());
        nextRoundBtn.gameObject.SetActive(false);

        refillBtn = CreateButton("RefillBtn", actionBar.transform, "+$1,000", new Vector2(-660f, 16f), new Vector2(160f, 56f),
            new Color(0.24f, 0.54f, 0.42f, 1f), () => activeController?.RefillChips());
        refillBtn.gameObject.SetActive(false);

        // Toast
        toastText = CreateTMP("ToastText", root, "", 28, FontStyles.Bold, new Color(1f, 0.88f, 0.32f, 1f));
        SetAnchors(toastText.rectTransform, 0.5f, 1f, 0.5f, 1f, new Vector2(0f, -104f), new Vector2(760f, 46f));
        toastText.alignment = TextAlignmentOptions.Center;
        toastText.gameObject.SetActive(false);
    }

    private SeatSlotUI CreateSeatSlot(int index, Transform parent, Vector2 offset)
    {
        GameObject root = CreatePanel($"Seat_{index}", parent, new Color(0.05f, 0.12f, 0.09f, 0.94f));
        SetAnchors(root.GetComponent<RectTransform>(), 0.5f, 0.5f, 0.5f, 0.5f, offset, new Vector2(400f, 176f));

        GameObject borderObj = CreatePanel("Border", root.transform, new Color(1f, 1f, 1f, 0.15f));
        StretchFull(borderObj.GetComponent<RectTransform>());
        Outline outline = root.AddComponent<Outline>();
        outline.effectColor = new Color(1f, 1f, 1f, 0.18f);
        outline.effectDistance = new Vector2(3f, -3f);

        GameObject avObj = new GameObject("Avatar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        avObj.transform.SetParent(root.transform, false);
        Image avImg = avObj.GetComponent<Image>();
        avImg.sprite = emptySeatSprite;
        avImg.preserveAspect = true;
        SetAnchors(avImg.rectTransform, 0f, 1f, 0f, 1f, new Vector2(16f, -16f), new Vector2(68f, 68f));

        TextMeshProUGUI nameTxt = CreateTMP("Name", root.transform, "Seat", 22, FontStyles.Bold, Color.white);
        SetAnchors(nameTxt.rectTransform, 0f, 1f, 0f, 1f, new Vector2(96f, -14f), new Vector2(280f, 30f));

        TextMeshProUGUI tagTxt = CreateTMP("Tag", root.transform, "AI BOT", 15, FontStyles.Bold, Color.cyan);
        SetAnchors(tagTxt.rectTransform, 0f, 1f, 0f, 1f, new Vector2(96f, -44f), new Vector2(120f, 22f));

        TextMeshProUGUI chipsTxt = CreateTMP("Chips", root.transform, "$2000", 20, FontStyles.Bold, new Color(0.45f, 0.96f, 0.65f, 1f));
        SetAnchors(chipsTxt.rectTransform, 0f, 1f, 0f, 1f, new Vector2(96f, -66f), new Vector2(150f, 26f));

        TextMeshProUGUI statusTxt = CreateTMP("Status", root.transform, "BLIND", 16, FontStyles.Bold, Color.yellow);
        SetAnchors(statusTxt.rectTransform, 1f, 1f, 1f, 1f, new Vector2(-14f, -44f), new Vector2(180f, 24f));
        statusTxt.alignment = TextAlignmentOptions.MidlineRight;

        SeatSlotUI slot = new SeatSlotUI
        {
            Root = root,
            Border = borderObj.GetComponent<Image>(),
            Avatar = avImg,
            NameText = nameTxt,
            TagText = tagTxt,
            ChipsText = chipsTxt,
            StatusBadge = statusTxt
        };

        for (int c = 0; c < 3; c++)
        {
            GameObject cObj = new GameObject($"Card_{c}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            cObj.transform.SetParent(root.transform, false);
            Image cImg = cObj.GetComponent<Image>();
            cImg.sprite = cardBackSprite;
            cImg.preserveAspect = true;
            SetAnchors(cImg.rectTransform, 0f, 0f, 0f, 0f, new Vector2(110f + c * 62f, 12f), new Vector2(54f, 76f));
            slot.CardImages[c] = cImg;
        }

        return slot;
    }

    private TMP_InputField CreateInputField(string name, Transform parent, string placeholder, string initialValue, Vector2 pos, Vector2 size)
    {
        GameObject obj = CreatePanel(name, parent, new Color(0.04f, 0.10f, 0.08f, 1f));
        SetAnchors(obj.GetComponent<RectTransform>(), 0.5f, 0.5f, 0.5f, 0.5f, pos, size);

        GameObject textArea = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        textArea.transform.SetParent(obj.transform, false);
        RectTransform taRt = textArea.GetComponent<RectTransform>();
        StretchFull(taRt);
        taRt.offsetMin = new Vector2(14f, 6f);
        taRt.offsetMax = new Vector2(-14f, -6f);

        TextMeshProUGUI ph = CreateTMP("Placeholder", textArea.transform, placeholder, 21, FontStyles.Italic, new Color(0.6f, 0.7f, 0.65f, 0.7f));
        StretchFull(ph.rectTransform);
        ph.alignment = TextAlignmentOptions.MidlineLeft;

        TextMeshProUGUI txt = CreateTMP("Text", textArea.transform, "", 22, FontStyles.Normal, Color.white);
        StretchFull(txt.rectTransform);
        txt.alignment = TextAlignmentOptions.MidlineLeft;

        TMP_InputField field = obj.AddComponent<TMP_InputField>();
        field.textViewport = taRt;
        field.textComponent = txt;
        field.placeholder = ph;
        field.text = initialValue;
        return field;
    }

    private static GameObject CreatePanel(string name, Transform parent, Color color)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        obj.transform.SetParent(parent, false);
        obj.GetComponent<Image>().color = color;
        return obj;
    }

    private TextMeshProUGUI CreateTMP(string name, Transform parent, string text, float size, FontStyles style, Color color)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
        obj.transform.SetParent(parent, false);
        TextMeshProUGUI tmp = obj.GetComponent<TextMeshProUGUI>();
        if (font != null) tmp.font = font;
        tmp.text = text;
        tmp.fontSize = size;
        tmp.fontStyle = style;
        tmp.color = color;
        return tmp;
    }

    private Button CreateButton(string name, Transform parent, string label, Vector2 bottomOffset, Vector2 size, Color bg, UnityEngine.Events.UnityAction onClick)
    {
        GameObject obj = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        obj.transform.SetParent(parent, false);
        RectTransform rt = obj.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0f);
        rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = bottomOffset;
        rt.sizeDelta = size;
        obj.GetComponent<Image>().color = bg;

        Button btn = obj.GetComponent<Button>();
        btn.onClick.AddListener(onClick);

        TextMeshProUGUI tmp = CreateTMP("Label", obj.transform, label, 21, FontStyles.Bold, Color.white);
        StretchFull(tmp.rectTransform);
        tmp.alignment = TextAlignmentOptions.Center;
        return btn;
    }

    private static void SetAnchors(RectTransform rt, float minX, float minY, float maxX, float maxY, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = new Vector2(minX, minY);
        rt.anchorMax = new Vector2(maxX, maxY);
        rt.pivot = new Vector2(minX, minY);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private static void StretchFull(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static TMP_FontAsset GetFallbackFont()
    {
        if (TMP_Settings.defaultFontAsset != null) return TMP_Settings.defaultFontAsset;
        Font builtin = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (builtin == null) builtin = Font.CreateDynamicFontFromOSFont("Arial", 32);
        return builtin != null ? TMP_FontAsset.CreateFontAsset(builtin) : null;
    }
}
