using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using LLMUnity;

/// <summary>
/// duck ile yazılı sohbet penceresi (kod ile kurulur)
/// - solda sohbet listesi ve "Yeni sohbet", sağda konuşma; "Hafıza" ile duck'ın bildikleri listelenir
/// - sohbetler json dosyasında saklanır, seçilen sohbetin son satırları modele yeniden yüklenir
/// - shift+I açar, Esc kapatır, sohbet açıkken zaman durmaz (CController.Busy)
/// </summary>
public class ChatInterface : MonoBehaviour
{
    [Serializable]
    public class Line
    {
        public string role;
        public string text;
    }

    [Serializable]
    public class Session
    {
        public string id;
        public string title;
        public List<Line> lines = new List<Line>();
    }

    [Serializable]
    public class Store
    {
        public string currentId;
        public List<Session> sessions = new List<Session>();
    }

    private const string RoleUser = "user";
    private const string RoleBot = "bot";
    private const string RoleNote = "note"; // modele gitmeyen küçük bilgi satırı

    [Header("Req :")]
    [SerializeField] private LLMAgent activeLLMCharacter; // eski LLMCharacter da atanabilir (alt sınıf)
    [SerializeField] private CController duck; // boşsa sahnede aranır
    [SerializeField] private DuckMemory memory; // boşsa sahnede aranır
    [SerializeField] private GameObject chatPanel; // eski panel, yeni pencere varken kapalı tutulur

    [Header("Input")]
    [SerializeField] private KeyCode modifierKey = KeyCode.LeftShift;
    [SerializeField] private KeyCode toggleKey = KeyCode.I;
    [SerializeField] private KeyCode closeKey = KeyCode.Escape;

    [Header("Window")]
    [SerializeField] private Vector2 windowSize = new Vector2(1180f, 600f);
    [SerializeField] private float portraitWidth = 320f; // sağdaki duck portresi paneli
    [SerializeField] private float screenMargin = 20f;
    [SerializeField] private float sidebarWidth = 230f;
    [SerializeField] private float gap = 10f;
    [SerializeField] private float rowHeight = 40f;
    [SerializeField] private float headerHeight = 44f;
    [SerializeField] private float inputHeight = 44f;
    [SerializeField] private float sendWidth = 100f;
    [SerializeField] private float statusWidth = 300f; // başlıktaki model durumu yazısı

    [Header("Cevap Ayarı")]
    [SerializeField] private int maxTokens = 40; // modelin gereksiz uzayıp döngüye girmemesi için sınır
    [SerializeField] private int replayLines = 12; // sohbet seçilince modele yüklenen son satır sayısı
    [SerializeField] private int titleLength = 26;
    [SerializeField] private string fileName = "duck_chats.json";
    [SerializeField] private bool announceLearnFlag = true; // yeni bilgi öğrenince sohbete not düşer
    [SerializeField] private string[] blacklistedPatterns = { "yardımcı olabilirim", "yardım edebilirim", "neler yardım", "size nasıl" };

    [Header("Metin")]
    [SerializeField] private string botName = "Ördek";
    [SerializeField] private string userName = "Siz";
    [SerializeField] private string newTitle = "Yeni sohbet";
    [SerializeField] private string pokeNote = "Ördeği okşadın.";
    [SerializeField] private string thinkingText = "Düşünüyor...";
    [SerializeField] private string fallbackText = "Anlayamadım vak!";
    [SerializeField] private string noModelText = "Model yok. Ayarlar > Model bölümünden bir model seç.";
    [SerializeField] private string failedText = "Model açılamadı. Ayarlar > Model'den başka bir .gguf seç ya da Tanılama'ya bak.";
    [SerializeField] private float talkCharsPerSec = 14f; // sesi yokken ağız hareketi süresi için okuma hızı
    [SerializeField] private string loadingText = "Model hâlâ yükleniyor, birazdan tekrar dene.";
    [SerializeField] private string errorText = "Bir sorun oldu. Ayarlar > Tanılama'ya bak.";
    [SerializeField] private Color userColor = new Color(.6f, .9f, .45f, 1f);
    [SerializeField] private Color botColor = new Color(1f, .8f, 0f, 1f);

    private Store store = new Store();
    private Session current;
    private string path;
    private string basePrompt = "";
    private bool isOpen;
    private bool busyFlag;
    private bool needReplayFlag = true;
    private Line pendingLine;
    private int turnStart;
    private string lastReply = "";
    private DuckSettings settings;
    private DuckKnowledge knowledge;
    private DuckCommands commands;
    private DuckFace face;
    private bool newChatFlag; // komutla istenen yeni sohbet, tur bitince açılır
    private string kbContext = ""; // bu mesaj için bilgi tabanından gelen bağlam
    private ChatPortrait portrait;
    private RectTransform mainRect;
    private RectTransform portraitPanel;

    // arayüz
    private RectTransform window;
    private TextMeshProUGUI titleLabel;
    private TextMeshProUGUI statusLabel;
    private TextMeshProUGUI historyLabel;
    private ScrollRect historyScroll;
    private RectTransform sessionList;
    private RectTransform memoryList;
    private GameObject chatView;
    private GameObject memoryView;
    private TMP_InputField input;

    public bool IsOpen { get => isOpen; }
    public bool Busy { get => busyFlag; }
    public LLMAgent Agent { get => activeLLMCharacter; }
    public string ScenePrompt { get => basePrompt; } // sahnedeki orijinal sistem promptu

    // yazı alanı odaktayken büyük I yazmak sohbeti kapatmasın
    private bool IsTyping { get => isOpen && input != null && input.isFocused; }

    ////////////////////// unity fonksiyonları

    private void Start()
    {
        if (chatPanel != null) chatPanel.SetActive(false);
        if (DuckUI.Instance == null)
        {
            Debug.LogError("DuckUI sahnede yok, sohbet penceresi kurulamadı");
            enabled = false;
            return;
        }
        if (activeLLMCharacter == null) activeLLMCharacter = FindFirstObjectByType<LLMAgent>();
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (memory == null) memory = FindFirstObjectByType<DuckMemory>();
        if (activeLLMCharacter != null) basePrompt = activeLLMCharacter.systemPrompt;
        settings = DuckSettings.Instance;
        if (settings != null) settings.Changed += ApplySettings;
        if (DuckModels.Instance != null) DuckModels.Instance.Changed += OnModelChanged;
        ApplySettings();
        portrait = FindFirstObjectByType<ChatPortrait>();
        knowledge = DuckKnowledge.Instance;
        commands = DuckCommands.Instance;
        face = DuckFace.Instance;
        if (memory != null) memory.Changed += RefreshMemory;
        path = Path.Combine(Application.persistentDataPath, fileName);
        LoadStore();
        BuildWindow();
        window.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (isOpen && statusLabel != null) statusLabel.text = StatusText();
        if (isOpen && Input.GetKeyDown(closeKey)) Close();
        else if (Input.GetKeyDown(toggleKey) && Input.GetKey(modifierKey) && !IsTyping) Toggle();
    }

    private void OnDestroy()
    {
        if (memory != null) memory.Changed -= RefreshMemory;
        if (portrait != null) portrait.Poked -= OnPoke;
        if (settings != null) settings.Changed -= ApplySettings;
        if (DuckModels.Instance != null) DuckModels.Instance.Changed -= OnModelChanged;
    }

    /// <summary>
    /// ayarlardaki üretim değerlerini ajana uygular; sistem promptu bir sonraki mesajda yeniden kurulur
    /// </summary>
    private void ApplySettings()
    {
        ApplyPortraitLayout();
        if (activeLLMCharacter == null) return;
        activeLLMCharacter.numPredict = settings != null ? settings.Value.maxTokens : maxTokens;
        if (settings != null) activeLLMCharacter.temperature = settings.Value.temperature;
    }

    // model değişince ajan yeni LLM'e bağlanır, geçmiş bir sonraki mesajda yeniden yüklenir
    private void OnModelChanged() => needReplayFlag = true;

    ////////////////////// aç kapat

    // başlıkta model durumu: yükleniyor, hazır, hata (ayrıntı Ayarlar > Tanılama'da)
    private string StatusText()
    {
        LLM llm = activeLLMCharacter != null ? activeLLMCharacter.llm : null;
        if (llm == null) return "Model yok";
        if (llm.failed) return "Model açılamadı (Ayarlar > Tanılama)";
        if (DuckModels.Instance != null && DuckModels.Instance.Loading) return DuckModels.Instance.Status;
        if (!llm.started) return "Model yükleniyor...";
        return busyFlag ? "Düşünüyor..." : "Hazır";
    }

    public void Toggle()
    {
        if (isOpen) Close();
        else Open();
    }

    /// <summary>
    /// pencereyi açar, duck'a Busy bildirir; zaman durdurulmaz
    /// </summary>
    public void Open()
    {
        if (window == null) return;
        isOpen = true;
        DuckUI ui = DuckUI.Instance;
        window.sizeDelta = new Vector2(Mathf.Min(windowSize.x, ui.CanvasSize.x - screenMargin * 2f), Mathf.Min(windowSize.y, ui.CanvasSize.y - screenMargin * 2f));
        window.gameObject.SetActive(true);
        if (duck != null) duck.Busy = true;
        ApplyPortraitLayout();
        ShowChat();
        input.ActivateInputField();
    }

    public void OpenMemory()
    {
        Open();
        ShowMemory();
    }

    public void Close()
    {
        if (window == null) return;
        isOpen = false;
        window.gameObject.SetActive(false);
        if (duck != null) duck.Busy = false;
        if (portrait != null) portrait.Show(false);
    }

    private void ShowChat()
    {
        chatView.SetActive(true);
        memoryView.SetActive(false);
        titleLabel.text = current.title;
        RefreshHistory();
    }

    private void ShowMemory()
    {
        chatView.SetActive(false);
        memoryView.SetActive(true);
        titleLabel.text = "Hafıza";
        RefreshMemory();
    }

    ////////////////////// pencere kurulumu

    /// <summary>
    /// başlık, sol kenar (sohbetler), ana alan (konuşma ve hafıza görünümü) kurulur
    /// </summary>
    private void BuildWindow()
    {
        DuckUI ui = DuckUI.Instance;
        window = ui.Box(ui.CanvasRect, "ChatWindow", ui.Panel).rectTransform;
        window.anchorMin = new Vector2(.5f, .5f);
        window.anchorMax = new Vector2(.5f, .5f);
        BuildHeader(ui);
        BuildSidebar(ui);
        mainRect = ui.NewRect(window, "Main");
        DuckUI.Place(mainRect, Vector2.zero, Vector2.one, new Vector2(sidebarWidth + gap * 2f, gap), new Vector2(-gap, -(headerHeight + gap)));
        BuildChatView(ui, mainRect);
        BuildMemoryView(ui, mainRect);
        BuildPortrait(ui);
        ShowChat();
        ShowSessions();
    }

    /// <summary>
    /// sağ kenarda duck portresi paneli; ChatPortrait kamerasının görüntüsünü buraya basar
    /// </summary>
    private void BuildPortrait(DuckUI ui)
    {
        if (portrait == null) return;
        portraitPanel = ui.Box(window, "Portrait", ui.PanelAlt).rectTransform;
        DuckUI.Place(portraitPanel, new Vector2(1f, 0f), Vector2.one, new Vector2(-(portraitWidth + gap), gap), new Vector2(-gap, -(headerHeight + gap)));
        portrait.Attach(ui, portraitPanel);
        portrait.Poked += OnPoke;
    }

    // portre açık / kapalıya göre ana alan genişler ya da daralır, kamera yalnızca pencere açıkken çizer
    private void ApplyPortraitLayout()
    {
        if (mainRect == null) return;
        bool show = portrait != null && (settings == null || settings.Value.portraitFlag);
        if (portraitPanel != null) portraitPanel.gameObject.SetActive(show);
        mainRect.offsetMax = new Vector2(show ? -(portraitWidth + gap * 2f) : -gap, mainRect.offsetMax.y);
        if (portrait != null) portrait.Show(show && isOpen);
    }

    // portreye tıklayınca duck tepki verir, sohbete küçük bir not düşer (modele gitmez)
    private void OnPoke()
    {
        DuckAvatar av = duck != null ? duck.Avatar : null;
        if (av != null) av.Poke();
        if (DuckMood.Instance != null) DuckMood.Instance.Interacted(DuckAnim.Pet);
        bool same = current.lines.Count > 0 && current.lines[current.lines.Count - 1].text == pokeNote;
        if (same) return;
        AddLine(RoleNote, pokeNote);
        RefreshHistory();
        SaveStore();
    }

    private void BuildHeader(DuckUI ui)
    {
        RectTransform header = ui.Box(window, "Header", ui.PanelAlt).rectTransform;
        DuckUI.Place(header, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -headerHeight), Vector2.zero);
        titleLabel = ui.Label(header, "", ui.FontSize + 2f, ui.Accent);
        DuckUI.Fit(titleLabel.rectTransform, gap * 1.5f, 0f, headerHeight + gap + statusWidth, 0f);
        statusLabel = ui.Label(header, "", ui.FontSize * .8f, ui.Dim, TextAlignmentOptions.Right);
        DuckUI.Place(statusLabel.rectTransform, new Vector2(1f, 0f), Vector2.one, new Vector2(-(headerHeight + gap + statusWidth), 0f), new Vector2(-(headerHeight + gap), 0f));
        Button close = ui.MakeButton(header, "X", Close);
        DuckUI.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 0f), Vector2.one, new Vector2(-headerHeight, 4f), new Vector2(-4f, -4f));
    }

    private void BuildSidebar(DuckUI ui)
    {
        RectTransform side = ui.NewRect(window, "Sidebar");
        DuckUI.Place(side, Vector2.zero, new Vector2(0f, 1f), new Vector2(gap, gap), new Vector2(gap + sidebarWidth, -(headerHeight + gap)));
        Button add = ui.MakeButton(side, "+ Yeni sohbet", StartNew, true);
        DuckUI.Place(add.GetComponent<RectTransform>(), new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -rowHeight), Vector2.zero);
        Button mem = ui.MakeButton(side, "Hafıza", ShowMemory);
        DuckUI.Place(mem.GetComponent<RectTransform>(), Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, rowHeight));
        ScrollRect list = ui.MakeScroll(side, out sessionList, ui.PanelAlt, 4f);
        DuckUI.Place(list.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0f, rowHeight + gap), new Vector2(0f, -(rowHeight + gap)));
    }

    private void BuildChatView(DuckUI ui, RectTransform main)
    {
        chatView = ui.NewRect(main, "ChatView").gameObject;
        DuckUI.Fit(chatView.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
        historyScroll = ui.MakeScroll(chatView.transform, out RectTransform content, ui.PanelAlt);
        DuckUI.Place(historyScroll.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0f, inputHeight + gap), Vector2.zero);
        historyLabel = ui.Label(content, "", ui.FontSize, ui.Text);
        input = ui.MakeInput(chatView.transform, "Bir şey yaz ve enter'a bas...", ss => Send());
        DuckUI.Place(input.GetComponent<RectTransform>(), Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(-(sendWidth + gap), inputHeight));
        Button send = ui.MakeButton(chatView.transform, "Gönder", Send, true);
        DuckUI.Place(send.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-sendWidth, 0f), new Vector2(0f, inputHeight));
    }

    private void BuildMemoryView(DuckUI ui, RectTransform main)
    {
        memoryView = ui.NewRect(main, "MemoryView").gameObject;
        DuckUI.Fit(memoryView.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
        ScrollRect list = ui.MakeScroll(memoryView.transform, out memoryList, ui.PanelAlt, 4f);
        DuckUI.Place(list.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0f, inputHeight + gap), Vector2.zero);
        Button clear = ui.MakeButton(memoryView.transform, "Hepsini unut", () => { if (memory != null) memory.Clear(); });
        DuckUI.Place(clear.GetComponent<RectTransform>(), Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, inputHeight));
    }

    ////////////////////// sohbet listesi

    private void LoadStore()
    {
        try
        {
            if (File.Exists(path)) JsonUtility.FromJsonOverwrite(File.ReadAllText(path), store);
        }
        catch (Exception e)
        {
            Debug.LogWarning("sohbetler okunamadı: " + e.Message);
        }
        if (store.sessions.Count == 0) NewSession();
        current = store.sessions.Find(ss => ss.id == store.currentId) ?? store.sessions[0];
        store.currentId = current.id;
    }

    private void SaveStore()
    {
        try
        {
            File.WriteAllText(path, JsonUtility.ToJson(store, true));
        }
        catch (Exception e)
        {
            Debug.LogWarning("sohbetler yazılamadı: " + e.Message);
        }
    }

    private Session NewSession()
    {
        Session gg = new Session { id = Guid.NewGuid().ToString("N"), title = newTitle };
        store.sessions.Insert(0, gg);
        return gg;
    }

    // boş bir sohbet zaten açıksa yenisini üretmez
    private void StartNew()
    {
        if (busyFlag) return;
        if (current.lines.Count > 0) Select(NewSession());
        else Select(current);
    }

    private void Select(Session s)
    {
        if (busyFlag) return;
        current = s;
        store.currentId = s.id;
        needReplayFlag = true; // model geçmişi bir sonraki mesajda bu sohbete göre kurulur
        ShowSessions();
        ShowChat();
        SaveStore();
        if (input != null) input.ActivateInputField();
    }

    private void Delete(Session s)
    {
        if (busyFlag) return;
        store.sessions.Remove(s);
        if (store.sessions.Count == 0) NewSession();
        if (s == current) Select(store.sessions[0]);
        else
        {
            ShowSessions();
            SaveStore();
        }
    }

    private void ShowSessions()
    {
        DuckUI ui = DuckUI.Instance;
        ui.Clear(sessionList);
        foreach (Session s in store.sessions)
        {
            RectTransform row = ui.NewRect(sessionList, "Row");
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
            Button pick = ui.MakeButton(row, s.title, () => Select(s), false, TextAlignmentOptions.Left);
            pick.image.color = s == current ? ui.Selected : ui.PanelAlt;
            DuckUI.Place(pick.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-(rowHeight + 4f), 0f));
            Button del = ui.MakeButton(row, "x", () => Delete(s));
            DuckUI.Place(del.GetComponent<RectTransform>(), new Vector2(1f, 0f), Vector2.one, new Vector2(-rowHeight, 0f), Vector2.zero);
        }
    }

    ////////////////////// hafıza görünümü

    private void RefreshMemory()
    {
        if (memoryList == null) return;
        DuckUI ui = DuckUI.Instance;
        ui.Clear(memoryList);
        if (memory == null) return;
        if (memory.Facts.Count == 0) ui.Label(memoryList, "Henüz seni tanımıyorum. \"Kedileri çok severim\" gibi şeyler yazarsan not alırım.", ui.FontSize, ui.Dim);
        foreach (DuckMemory.Fact f in new List<DuckMemory.Fact>(memory.Facts))
        {
            RectTransform row = ui.NewRect(memoryList, "Fact");
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
            string mark = f.like ? "<color=#7CE38B>seviyor</color>" : "<color=#FF7A7A>sevmiyor</color>";
            TextMeshProUGUI lb = ui.Label(row, mark + "  " + f.text.Replace("<", "<\u200B"), ui.FontSize, ui.Text);
            DuckUI.Place(lb.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-(rowHeight + 4f), 0f));
            Button del = ui.MakeButton(row, "x", () => memory.Remove(f));
            DuckUI.Place(del.GetComponent<RectTransform>(), new Vector2(1f, 0f), Vector2.one, new Vector2(-rowHeight, 0f), Vector2.zero);
        }
    }

    ////////////////////// konuşma

    private Line AddLine(string role, string text)
    {
        Line gg = new Line { role = role, text = text };
        current.lines.Add(gg);
        return gg;
    }

    /// <summary>
    /// yazıyı gönderir, cevabı akış halinde gösterir; cevap gelene kadar yeni mesaj alınmaz
    /// </summary>
    public async void Send()
    {
        if (busyFlag || activeLLMCharacter == null) return;
        string text = input.text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        input.text = "";
        input.ActivateInputField();
        busyFlag = true;
        AddUserTurn(text);
        string cmd = RunCommand(text, out string cmdName);
        if (cmd != null)
        {
            pendingLine.text = cmd; // komut: eylem yapıldı, model gerekmez
            AddLine(RoleNote, "Komut: " + cmdName);
            FinishTurn(true);
            return;
        }
        string direct = DirectAnswer(text, out string source);
        if (direct != null)
        {
            pendingLine.text = direct; // bilgi paketi kesin eşleşti: model gerekmez, internet gerekmez
            AddLine(RoleNote, source);
            FinishTurn(true);
            return;
        }
        bool ok = false;
        try
        {
            string problem = LlmProblem();
            if (problem != null) Fail(problem);
            else
            {
                await Reply(text);
                ok = true;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("sohbet hatası: " + e.Message);
            needReplayFlag = true; // model geçmişi yarım kaldı, sonraki mesajda yeniden kurulur
            Fail(LlmProblem() ?? errorText);
        }
        FinishTurn(ok);
    }

    /// <summary>
    /// kullanıcı satırı ve bekleme satırı hemen eklenir: model hazır olmasa da mesaj görünür, hafıza öğrenmesi çalışır
    /// </summary>
    private void AddUserTurn(string text)
    {
        turnStart = current.lines.Count; // model geçmişine yalnızca bundan öncesi yüklenir
        AddLine(RoleUser, text);
        if (current.title == newTitle) current.title = Shorten(text);
        store.sessions.Remove(current);
        store.sessions.Insert(0, current);
        Learn(text);
        if (DuckMood.Instance != null) DuckMood.Instance.Chatted();
        pendingLine = AddLine(RoleBot, thinkingText);
        if (face != null) face.Thinking(true);
        lastReply = "";
        titleLabel.text = current.title;
        ShowSessions();
        RefreshHistory();
    }

    /// <summary>
    /// yüz: cevap beklerken düşünme biter, geçerli cevabın duygusu yüze yansır, sesi yoksa ağız cevap uzunluğunca oynar
    /// </summary>
    private void ShowEmotion(bool ok, Line line)
    {
        if (face == null) return;
        face.Thinking(false);
        if (!ok) return;
        face.React(DuckFace.Detect(line.text));
        face.Talk(line.text.Length / Mathf.Max(talkCharsPerSec, Mathf.Epsilon));
    }

    // sohbet komutları açıksa cümleyi komut olarak dener; komut değilse null
    private string RunCommand(string text, out string name)
    {
        name = "";
        bool on = commands != null && settings != null && settings.Value.commandsFlag;
        return on ? commands.Handle(text, out name) : null;
    }

    // komutla istenen yeni sohbet, mevcut tur bitince açılır
    public void NewChat() => newChatFlag = true;

    // bilgi tabanı açıksa ve kesin eşleşme varsa kayıttaki cevap (ve kaynak notu), yoksa null
    private string DirectAnswer(string text, out string source)
    {
        source = "";
        bool on = knowledge != null && settings != null && settings.Value.knowledgeFlag && settings.Value.knowledgeDirectFlag;
        DuckKnowledge.Entry e = on ? knowledge.Direct(text) : null;
        if (e == null) return null;
        source = "Bilgi paketi: " + e.title;
        return e.answer;
    }

    private async Task Reply(string text)
    {
        await ReplayIfNeeded(turnStart);
        bool useKb = knowledge != null && (settings == null || settings.Value.knowledgeFlag);
        kbContext = useKb ? knowledge.Context(text) : "";
        ApplyPrompt();
        string result = await activeLLMCharacter.Chat(text, HandleReply);
        pendingLine.text = Clean(string.IsNullOrEmpty(lastReply) ? result : lastReply);
    }

    // hata satırı not olarak gösterilir, modele geçmiş olarak gitmez
    private void Fail(string message)
    {
        pendingLine.role = RoleNote;
        pendingLine.text = message;
    }

    private void FinishTurn(bool ok)
    {
        if (string.IsNullOrEmpty(pendingLine.text)) pendingLine.text = fallbackText;
        bool speak = ok && settings != null && settings.Value.speakChatFlag && DuckVoice.Instance != null;
        if (speak) DuckVoice.Instance.Speak(pendingLine.text);
        ShowEmotion(ok, pendingLine);
        pendingLine = null;
        busyFlag = false;
        RefreshHistory();
        SaveStore();
        if (!newChatFlag) return;
        newChatFlag = false;
        StartNew();
    }

    // model kullanılabilir mi: değilse kullanıcıya gösterilecek açıklama, hazırsa null
    private string LlmProblem()
    {
        LLM llm = activeLLMCharacter.llm;
        if (llm == null) return noModelText;
        if (llm.failed) return failedText;
        bool loading = DuckModels.Instance != null && DuckModels.Instance.Loading;
        return loading || !llm.started || activeLLMCharacter.llmAgent == null ? loadingText : null;
    }

    /// <summary>
    /// duck'ın kendi başına sorduğu tek seferlik soru, sohbet geçmişine yazılmaz
    /// </summary>
    public async void Ask(string query, Action<string> done)
    {
        if (busyFlag || activeLLMCharacter == null || LlmProblem() != null)
        {
            done?.Invoke("");
            return;
        }
        busyFlag = true;
        string reply = "";
        kbContext = ""; // tek seferlik sorularda bilgi bağlamı yok
        try
        {
            ApplyPrompt();
            reply = await activeLLMCharacter.Chat(query, null, null, false);
        }
        catch (Exception e)
        {
            Debug.LogWarning("soru hatası: " + e.Message);
        }
        busyFlag = false;
        done?.Invoke(Clean(reply));
    }

    // sistem promptu + duck'ın bildikleri, değişmediyse model tarafı yeniden kurulmaz
    private void ApplyPrompt()
    {
        string core = settings != null ? settings.BuildPrompt(basePrompt) : basePrompt;
        bool useMemory = memory != null && (settings == null || settings.Value.memoryFlag);
        activeLLMCharacter.systemPrompt = core + (useMemory ? memory.PromptBlock() : "") + kbContext;
    }

    private void Learn(string text)
    {
        if (memory == null) return;
        foreach (DuckMemory.Fact f in memory.Learn(text))
        {
            if (announceLearnFlag && f.count == 1) AddLine(RoleNote, $"Not aldım: {f.text} {(f.like ? "seviyorsun" : "sevmiyorsun")}");
        }
    }

    // model geçmişi akışta cumulative geliyorsa üstüne yazar, parça geliyorsa ekler
    private void HandleReply(string incoming)
    {
        if (incoming.StartsWith(lastReply, StringComparison.Ordinal)) lastReply = incoming;
        else lastReply += incoming;
        string gg = Clean(lastReply);
        if (pendingLine == null || string.IsNullOrEmpty(gg)) return;
        pendingLine.text = gg;
        RefreshHistory();
    }

    /// <summary>
    /// seçili sohbetin son satırlarını (kullanıcı-duck çiftleri) modelin geçmişine yükler
    /// </summary>
    private async Task ReplayIfNeeded(int end)
    {
        if (!needReplayFlag) return;
        await activeLLMCharacter.ClearHistory();
        List<Line> msgs = current.lines.GetRange(0, Mathf.Clamp(end, 0, current.lines.Count)).FindAll(ll => ll.role != RoleNote);
        for (int i = Mathf.Max(0, msgs.Count - replayLines); i + 1 < msgs.Count; i++)
        {
            if (msgs[i].role != RoleUser || msgs[i + 1].role != RoleBot) continue;
            await activeLLMCharacter.AddUserMessage(msgs[i].text);
            await activeLLMCharacter.AddAssistantMessage(msgs[i + 1].text);
            i++;
        }
        needReplayFlag = false; // yalnızca geçmiş tamamen yüklenince
    }

    ////////////////////// görünüm

    private void RefreshHistory()
    {
        if (historyLabel == null) return;
        StringBuilder sb = new StringBuilder();
        foreach (Line l in current.lines) sb.AppendLine(Format(l));
        historyLabel.text = sb.ToString();
        LayoutRebuilder.ForceRebuildLayoutImmediate(historyLabel.transform.parent as RectTransform);
        historyScroll.verticalNormalizedPosition = 0f;
    }

    // kullanıcı ya da model metnindeki "<" işaretleri etiket sanılmasın
    private string Format(Line l)
    {
        string t = l.text.Replace("<", "<\u200B");
        if (l.role == RoleUser) return $"<color=#{ColorUtility.ToHtmlStringRGB(userColor)}><b>{userName}:</b></color> {t}";
        if (l.role == RoleBot) return $"<color=#{ColorUtility.ToHtmlStringRGB(botColor)}><b>{botName}:</b></color> {t}";
        return $"<color=#{ColorUtility.ToHtmlStringRGB(DuckUI.Instance.Dim)}><i>{t}</i></color>";
    }

    private string Shorten(string text) => text.Length <= titleLength ? text : text.Substring(0, titleLength) + "...";

    ////////////////////// cevap temizleme

    /// <summary>
    /// sistem etiketlerini ve hazır çöp kalıpları ("size nasıl yardımcı olabilirim" vb.) ayıklar
    /// </summary>
    public string Clean(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        string gg = Regex.Replace(raw, @"<\|[^|>]*\|>", "");
        gg = Regex.Replace(gg, @"(?im)^\s*(assistant|user|system)\s*:?\s*$", "").Trim();
        List<string> valid = new List<string>();
        foreach (string s in Regex.Split(gg, @"(?<=[.?!])"))
        {
            string t = s.Trim();
            if (t.Length >= 2 && !HasBlacklisted(t)) valid.Add(t);
        }
        return valid.Count == 0 ? gg : string.Join(" ", valid);
    }

    private bool HasBlacklisted(string sentence)
    {
        foreach (string gg in blacklistedPatterns)
        {
            if (sentence.IndexOf(gg, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        }
        return false;
    }
}
