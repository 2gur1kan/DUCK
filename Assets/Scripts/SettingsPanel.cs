using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// oyun içi ayar penceresi: Model, Kişilik, Ses ve Genel sekmeleri
/// - tüm değişiklikler DuckSettings üzerinden kaydedilir ve anında uygulanır
/// - model yükleme DuckModels'e, seslendirme DuckVoice'a devredilir
/// - sekme içerikleri her açılışta kodla yeniden kurulur
/// </summary>
public class SettingsPanel : MonoBehaviour
{
    [Header("Req :")]
    [SerializeField] private ChatInterface chat;
    [SerializeField] private CController duck;

    [Header("Window")]
    [SerializeField] private Vector2 windowSize = new Vector2(920f, 640f);
    [SerializeField] private float screenMargin = 20f;
    [SerializeField] private float tabWidth = 150f;
    [SerializeField] private float gap = 10f;
    [SerializeField] private float rowHeight = 40f;
    [SerializeField] private float listRowHeight = 58f;
    [SerializeField] private float headerHeight = 44f;
    [SerializeField] private float personaHeight = 160f;
    [SerializeField] private float diagRefreshSec = 1f;
    [SerializeField] private string[] perfNames = { "Otomatik", "Yüksek (sabit)", "Tasarruf (sabit)" };

    [Header("Text")]
    [SerializeField] private string[] tabNames = { "Model", "Kişilik", "Ses", "Genel", "Sistem", "Tanılama" };
    [SerializeField] private string[] engineNames = { "Kapalı", "Windows (SAPI)", "Piper (model dosyası)", "Yerel sunucu (HTTP)", "Komut (CLI)" };
    [SerializeField] private string[] contextNames = { "Otomatik", "1024", "2048", "4096", "8192" };
    [SerializeField] private int[] contextValues = { 0, 1024, 2048, 4096, 8192 };
    [SerializeField] private string personaTestQuery = "Kendini kısaca tanıt.";
    [SerializeField] private string voiceTestLine = "Merhaba! Ben Ördek, sesim böyle çıkıyor vak!";

    private DuckSettings settings;
    private DuckModels models;
    private DuckVoice voice;
    private RectTransform window;
    private RectTransform content;
    private TextMeshProUGUI titleLabel;
    private ScrollRect scroll;
    private bool isOpen;
    private int tab;
    private string selectedPath; // model listesinde seçili satır
    private List<DuckVoice.VoiceInfo> sapiVoices;
    private TextMeshProUGUI diagLabel;
    private float nextDiag;

    public bool IsOpen { get => isOpen; }

    ////////////////////// unity fonksiyonları

    private void Start()
    {
        DuckUI ui = DuckUI.Instance;
        if (ui == null) return;
        settings = DuckSettings.Instance;
        models = DuckModels.Instance;
        voice = DuckVoice.Instance;
        if (chat == null) chat = FindFirstObjectByType<ChatInterface>();
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (models != null) models.Changed += OnModelsChanged;
        Build(ui);
        window.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (isOpen && Input.GetKeyDown(KeyCode.Escape)) Close();
        if (isOpen && tab == 5 && diagLabel != null && Time.unscaledTime >= nextDiag)
        {
            nextDiag = Time.unscaledTime + diagRefreshSec;
            if (DuckDiagnostics.Instance != null) diagLabel.text = DuckDiagnostics.Instance.Report();
        }
    }

    private void OnDestroy()
    {
        if (models != null) models.Changed -= OnModelsChanged;
    }

    private void OnModelsChanged()
    {
        if (isOpen && tab == 0) ShowTab(0);
    }

    ////////////////////// aç kapat

    public void Open()
    {
        if (window == null || settings == null) return;
        isOpen = true;
        DuckUI ui = DuckUI.Instance;
        window.sizeDelta = new Vector2(Mathf.Min(windowSize.x, ui.CanvasSize.x - screenMargin * 2f), Mathf.Min(windowSize.y, ui.CanvasSize.y - screenMargin * 2f));
        window.gameObject.SetActive(true);
        ShowTab(tab);
    }

    // ayarları belirli sekmede açar (sohbet komutları kullanır)
    public void OpenTab(int i)
    {
        tab = Mathf.Clamp(i, 0, tabNames.Length - 1);
        Open();
    }

    public void Close()
    {
        if (window == null) return;
        isOpen = false;
        window.gameObject.SetActive(false);
    }

    ////////////////////// pencere kurulumu

    private void Build(DuckUI ui)
    {
        window = ui.Box(ui.CanvasRect, "SettingsWindow", ui.Panel).rectTransform;
        window.anchorMin = new Vector2(.5f, .5f);
        window.anchorMax = new Vector2(.5f, .5f);
        RectTransform header = ui.Box(window, "Header", ui.PanelAlt).rectTransform;
        DuckUI.Place(header, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -headerHeight), Vector2.zero);
        titleLabel = ui.Label(header, "", ui.FontSize + 2f, ui.Accent);
        DuckUI.Fit(titleLabel.rectTransform, gap * 1.5f, 0f, headerHeight + gap, 0f);
        Button close = ui.MakeButton(header, "X", Close);
        DuckUI.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 0f), Vector2.one, new Vector2(-headerHeight, 4f), new Vector2(-4f, -4f));

        RectTransform tabs = ui.NewRect(window, "Tabs");
        DuckUI.Place(tabs, Vector2.zero, new Vector2(0f, 1f), new Vector2(gap, gap), new Vector2(gap + tabWidth, -(headerHeight + gap)));
        for (int i = 0; i < tabNames.Length; i++)
        {
            int idx = i;
            Button b = ui.MakeButton(tabs, tabNames[i], () => ShowTab(idx));
            DuckUI.Place(b.GetComponent<RectTransform>(), new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -(rowHeight * (i + 1) + gap * i)), new Vector2(0f, -(rowHeight + gap) * i));
        }
        scroll = ui.MakeScroll(window, out content, ui.PanelAlt, gap / 2f);
        DuckUI.Place(scroll.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(tabWidth + gap * 2f, gap), new Vector2(-gap, -(headerHeight + gap)));
    }

    private void ShowTab(int i)
    {
        DuckUI ui = DuckUI.Instance;
        tab = Mathf.Clamp(i, 0, tabNames.Length - 1);
        titleLabel.text = "Ayarlar - " + tabNames[tab];
        ui.Clear(content);
        if (tab == 0) BuildModelTab(ui);
        else if (tab == 1) BuildPersonaTab(ui);
        else if (tab == 2) BuildVoiceTab(ui);
        else if (tab == 3) BuildGeneralTab(ui);
        else if (tab == 4) BuildSystemTab(ui);
        else BuildDiagTab(ui);
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
    }

    ////////////////////// ortak parçalar

    private TextMeshProUGUI Note(DuckUI ui, string text, Color color)
    {
        TextMeshProUGUI gg = ui.Label(content, text, ui.FontSize, color);
        gg.gameObject.AddComponent<LayoutElement>().minHeight = rowHeight / 2f;
        return gg;
    }

    // yan yana eşit genişlikte düğmeler
    private void ButtonRow(DuckUI ui, params (string label, System.Action act)[] items)
    {
        RectTransform row = ui.NewRect(content, "Buttons");
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        for (int i = 0; i < items.Length; i++)
        {
            Button b = ui.MakeButton(row, items[i].label, items[i].act);
            float a = (float)i / items.Length;
            float z = (float)(i + 1) / items.Length;
            DuckUI.Place(b.GetComponent<RectTransform>(), new Vector2(a, 0f), new Vector2(z, 1f), new Vector2(i == 0 ? 0f : gap / 2f, 0f), new Vector2(i == items.Length - 1 ? 0f : -gap / 2f, 0f));
        }
    }

    private void ToggleRow(DuckUI ui, string label, bool value, System.Action<bool> set) => ui.MakeToggle(ui.Row(content, label, rowHeight), value, v =>
    {
        set(v);
        settings.Apply();
    });

    private void SliderRow(DuckUI ui, string label, float min, float max, float value, bool whole, System.Func<float, string> format, System.Action<float> set) => ui.MakeSlider(ui.Row(content, label, rowHeight), min, max, value, whole, format, v =>
    {
        set(v);
        settings.Apply();
    });

    private void ChoiceRow(DuckUI ui, string label, string[] options, int index, System.Action<int> set) => ui.MakeChoice(ui.Row(content, label, rowHeight), options, index, i =>
    {
        set(i);
        settings.Apply();
    });

    // seçili satırı vurgulanan liste düğmesi
    private void ListButton(DuckUI ui, string text, bool selected, System.Action click)
    {
        Button b = ui.MakeButton(content, text, click, false, TextAlignmentOptions.Left);
        b.image.color = selected ? ui.Selected : ui.PanelAlt;
        b.gameObject.AddComponent<LayoutElement>().preferredHeight = listRowHeight;
    }

    private void OpenFolder(string path) => System.Diagnostics.Process.Start("explorer.exe", "\"" + path + "\"");

    ////////////////////// model sekmesi

    /// <summary>
    /// çalışan model, klasördeki modeller (uyumluluk bilgisiyle), yükleme düğmeleri ve üretim ayarları
    /// </summary>
    private void BuildModelTab(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        if (models == null)
        {
            Note(ui, "Model yöneticisi sahnede yok.", ui.Dim);
            return;
        }
        Note(ui, models.Loading || models.Status.Length > 0 ? models.Status : "Model klasörü: " + DuckModels.Dir("LLM"), ui.Accent);
        foreach (DuckModels.Info i in models.ScanLlm())
        {
            DuckModels.Info m = i;
            string detail = m.ok ? m.arch + ", " + (m.ctx / 1024) + "k bağlam, " + m.mb + " MB" + (m.known ? "" : ", mimari listede yok (denenebilir)") : "uyumsuz: " + m.note;
            bool running = m.path == models.CurrentPath;
            string text = (m.builtin ? "[Yerleşik] " : "") + m.name + (running ? "   <color=#7CE38B>çalışıyor</color>" : "") + "\n<size=80%>" + detail + "</size>";
            ListButton(ui, text, m.path == (selectedPath ?? models.CurrentPath), () =>
            {
                selectedPath = m.path;
                ShowTab(0);
            });
        }
        ButtonRow(ui, ("Seçileni yükle", LoadSelected), ("Klasörü aç", () => OpenFolder(DuckModels.Dir("LLM"))), ("Yenile", () => ShowTab(0)));
        Note(ui, "Aşağıdaki iki ayar modeli yeniden yüklerken uygulanır:", ui.Dim);
        int ctxIndex = System.Array.IndexOf(contextValues, d.contextSize);
        ChoiceRow(ui, "Bağlam boyutu", contextNames, Mathf.Max(ctxIndex, 0), i => d.contextSize = contextValues[i]);
        SliderRow(ui, "GPU katmanı", -1f, 99f, d.gpuLayers, true, v => v < 0f ? "mevcut" : v.ToString("0"), v => d.gpuLayers = (int)v);
        Note(ui, "Aşağıdakiler anında uygulanır:", ui.Dim);
        SliderRow(ui, "Yaratıcılık (sıcaklık)", 0f, 2f, d.temperature, false, v => v.ToString("0.00"), v => d.temperature = v);
        SliderRow(ui, "En uzun cevap (token)", 8f, 256f, d.maxTokens, true, v => v.ToString("0"), v => d.maxTokens = (int)v);
    }

    private async void LoadSelected()
    {
        if (models == null || models.Loading) return;
        string path = selectedPath ?? models.CurrentPath;
        if (path == models.CurrentPath) return;
        bool ok = await models.Load(path);
        if (!ok) return;
        settings.Value.llmPath = path;
        settings.Apply();
    }

    ////////////////////// kişilik sekmesi

    /// <summary>
    /// hazır kişilik, serbest tarif, uzunluk / ton / hitap / "vak" sıklığı ve hafıza kullanımı
    /// </summary>
    private void BuildPersonaTab(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        string[] names = new string[settings.Presets.Length];
        for (int i = 0; i < names.Length; i++) names[i] = settings.Presets[i].name;
        ui.MakeChoice(ui.Row(content, "Hazır kişilik", rowHeight), names, d.personaPreset, i =>
        {
            d.personaPreset = i;
            d.persona = settings.Presets[i].text;
            settings.Apply();
            ShowTab(1);
        });
        Note(ui, "Kişilik tarifi (modele sistem promptu olarak gider, boşsa sahnedeki varsayılan kullanılır):", ui.Dim);
        RectTransform holder = ui.NewRect(content, "Persona");
        holder.gameObject.AddComponent<LayoutElement>().preferredHeight = personaHeight;
        TMP_InputField input = ui.MakeInput(holder, "Örn. Sen Ördek'sin, neşeli bir masaüstü arkadaşısın...", null, true);
        DuckUI.Fit(input.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
        input.text = string.IsNullOrWhiteSpace(d.persona) && chat != null ? chat.ScenePrompt : d.persona;
        input.onEndEdit.AddListener(t =>
        {
            d.persona = chat != null && t == chat.ScenePrompt ? "" : t; // değişmediyse sahne promptuna bağlı kal
            settings.Apply();
        });
        ChoiceRow(ui, "Cevap uzunluğu", settings.LengthLabels, d.lengthIndex, i => d.lengthIndex = i);
        ChoiceRow(ui, "Ton", settings.ToneLabels, d.toneIndex, i => d.toneIndex = i);
        ChoiceRow(ui, "\"Vak\" sıklığı", settings.VakLabels, d.vakIndex, i => d.vakIndex = i);
        ToggleRow(ui, "Resmi hitap (siz)", d.formalFlag, v => d.formalFlag = v);
        ToggleRow(ui, "Hakkımda öğrendiklerini kullan", d.memoryFlag, v => d.memoryFlag = v);
        ButtonRow(ui, ("Dene: kendini tanıt", TestPersona), ("Sıfırla (sahne varsayılanı)", ResetPersona));
    }

    private void TestPersona()
    {
        if (chat != null && duck != null) chat.Ask(personaTestQuery, r => duck.Say(r));
    }

    private void ResetPersona()
    {
        settings.Value.persona = "";
        settings.Value.personaPreset = 0;
        settings.Apply();
        ShowTab(1);
    }

    ////////////////////// ses sekmesi

    /// <summary>
    /// motor seçimi, ses listesi (sapi kurulu sesler / piper model dosyaları), hız, seviye ve test
    /// </summary>
    private void BuildVoiceTab(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        if (voice == null)
        {
            Note(ui, "Ses sistemi sahnede yok.", ui.Dim);
            return;
        }
        ChoiceRow(ui, "Ses motoru", engineNames, d.voiceEngine, i =>
        {
            d.voiceEngine = i;
            d.voiceName = "";
            ShowTab(2);
        });
        if (d.voiceEngine == (int)DuckVoice.VoiceEngine.Sapi) BuildSapiList(ui, d);
        if (d.voiceEngine == (int)DuckVoice.VoiceEngine.Piper) BuildPiperList(ui, d);
        if (d.voiceEngine == (int)DuckVoice.VoiceEngine.Http) BuildHttpFields(ui, d);
        if (d.voiceEngine == (int)DuckVoice.VoiceEngine.Command) BuildCommandFields(ui, d);
        SliderRow(ui, "Hız", -10f, 10f, d.voiceRate, true, v => v.ToString("0"), v => d.voiceRate = (int)v);
        SliderRow(ui, "Ses seviyesi", 0f, 100f, d.voiceVolume, true, v => v.ToString("0") + "%", v => d.voiceVolume = (int)v);
        ToggleRow(ui, "Balon cümlelerini seslendir", d.speakBubbleFlag, v => d.speakBubbleFlag = v);
        ToggleRow(ui, "Sohbet cevaplarını seslendir", d.speakChatFlag, v => d.speakChatFlag = v);
        if (voice.LastError.Length > 0) Note(ui, "Son hata: " + voice.LastError, ui.Accent);
        ButtonRow(ui, ("Test et", () => voice.Speak(voiceTestLine)), ("Sesi durdur", voice.Stop), ("Klasörü aç", () => OpenFolder(DuckModels.Dir("Voice"))), ("Yenile", () =>
        {
            sapiVoices = null;
            ShowTab(2);
        }));
    }

    private async void BuildSapiList(DuckUI ui, DuckSettings.Data d)
    {
        if (sapiVoices == null)
        {
            Note(ui, "Windows sesleri aranıyor...", ui.Dim);
            sapiVoices = await voice.ListSapi(true);
            if (isOpen && tab == 2) ShowTab(2);
            return;
        }
        if (sapiVoices.Count == 0) Note(ui, "Kurulu SAPI sesi bulunamadı. Windows Ayarlar > Zaman ve dil > Konuşma bölümünden ses ekleyebilirsin.", ui.Accent);
        ListButton(ui, "Otomatik (Türkçe ses varsa o)", d.voiceName == "", () => PickVoice(d, ""));
        foreach (DuckVoice.VoiceInfo v in sapiVoices)
        {
            DuckVoice.VoiceInfo vv = v;
            ListButton(ui, vv.name, d.voiceName == vv.id, () => PickVoice(d, vv.id));
        }
    }

    private void BuildPiperList(DuckUI ui, DuckSettings.Data d)
    {
        if (voice.PiperExe == null) Note(ui, "piper.exe bulunamadı. Piper klasörünü şuraya koy: " + System.IO.Path.Combine(DuckModels.Dir("Voice"), "piper"), ui.Accent);
        List<DuckVoice.VoiceInfo> list = voice.ListPiper();
        if (list.Count == 0) Note(ui, "Ses modeli (.onnx ve .onnx.json) bulunamadı: " + DuckModels.Dir("Voice"), ui.Dim);
        foreach (DuckVoice.VoiceInfo v in list)
        {
            DuckVoice.VoiceInfo vv = v;
            ListButton(ui, vv.name + "\n<size=80%>" + vv.note + "</size>", d.voiceName == vv.id, () =>
            {
                if (vv.ok) PickVoice(d, vv.id);
            });
        }
    }

    // tek satırlık metin alanı satırı, alan bırakılınca kaydedilir
    private void TextRow(DuckUI ui, string label, string value, System.Action<string> set)
    {
        TMP_InputField inp = ui.MakeInput(ui.Row(content, label, rowHeight), "", null);
        DuckUI.Fit(inp.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
        inp.text = value ?? "";
        inp.onEndEdit.AddListener(v =>
        {
            set(v.Trim());
            settings.Apply();
        });
    }

    // OpenAI uyumlu konuşma sunucusu (yerel ya da bulut); metin bu adrese gönderilir
    private void BuildHttpFields(DuckUI ui, DuckSettings.Data d)
    {
        Note(ui, "Metin aşağıdaki adrese gönderilir. Yerel bir sunucu (127.0.0.1) önerilir; bulut adresi yazarsan cümleler internete çıkar.", ui.Dim);
        TextRow(ui, "Adres", d.voiceUrl, v => d.voiceUrl = v);
        TextRow(ui, "Model", d.voiceModel, v => d.voiceModel = v);
        TextRow(ui, "Ses adı", d.voiceName, v => d.voiceName = v);
        TextRow(ui, "API anahtarı (varsa)", d.voiceKey, v => d.voiceKey = v);
    }

    // komut şablonu: {text} metin dosyası, {out} wav çıktısı, {voice} ses adı
    private void BuildCommandFields(DuckUI ui, DuckSettings.Data d)
    {
        Note(ui, "Komut şablonu: {line} metnin kendisi, {text} metin dosyası, {out} üretilecek wav, {voice} ses adı yerine geçer. Örn: pocket-tts-turkish generate --text {line} --voice {voice} -o {out}", ui.Dim);
        TextRow(ui, "Komut", d.voiceCmd, v => d.voiceCmd = v);
        TextRow(ui, "Ses adı", d.voiceName, v => d.voiceName = v);
    }

    private void PickVoice(DuckSettings.Data d, string id)
    {
        d.voiceName = id;
        settings.Apply();
        ShowTab(2);
    }

    ////////////////////// genel sekme

    // humanoid modeli olan duck için görünüm, duruş ve fareye bakış
    private void BuildLookSection(DuckUI ui, DuckSettings.Data d, DuckAvatar av)
    {
        ChoiceRow(ui, "Görünüm", new[] { "Sprite (2D)", "Humanoid (3D)" }, d.avatarMode, i => d.avatarMode = i);
        List<string> poses = av.PoseNames;
        if (poses.Count > 1) ChoiceRow(ui, "Duruş (pose)", poses.ToArray(), Mathf.Max(poses.IndexOf(d.poseName), 0), i => d.poseName = poses[i]);
        ToggleRow(ui, "Başı fareye çevir", d.lookFlag, v => d.lookFlag = v);
        ToggleRow(ui, "Yüz sinyallerini gönder", d.faceFlag, v => d.faceFlag = v);
        DuckFace fc = DuckFace.Instance;
        if (fc == null) return;
        Note(ui, "Yüz modülü: " + fc.Summary(), ui.Dim);
        ButtonRow(ui, ("Mutlu", () => fc.React(DuckEmotion.Happy, 3f)), ("Üzgün", () => fc.React(DuckEmotion.Sad, 3f)), ("Kızgın", () => fc.React(DuckEmotion.Angry, 3f)), ("Şaşkın", () => fc.React(DuckEmotion.Surprised, 3f)));
    }

    /// <summary>
    /// bilgi tabanı: kayıt sayısı, kullanım ve doğrudan cevap anahtarları, klasörü açma ve yenileme
    /// </summary>
    private void BuildKnowledgeSection(DuckUI ui, DuckSettings.Data d)
    {
        DuckKnowledge k = DuckKnowledge.Instance;
        ToggleRow(ui, "Sohbetten komut ver (müzik, dans...)", d.commandsFlag, v => d.commandsFlag = v);
        ToggleRow(ui, "Bilgi paketini kullan", d.knowledgeFlag, v => d.knowledgeFlag = v);
        ToggleRow(ui, "Kesin eşleşmede doğrudan cevap ver", d.knowledgeDirectFlag, v => d.knowledgeDirectFlag = v);
        if (k == null) return;
        Note(ui, "Bilgi kaydı: " + k.BuiltinCount + " yerleşik, " + k.UserCount + " klasörden (" + System.IO.Path.Combine(DuckModels.Dir(), "Bilgi") + ")", ui.Dim);
        ButtonRow(ui, ("Bilgi klasörünü aç", () => OpenFolder(DuckModels.Dir("Bilgi"))), ("Yenile", () =>
        {
            k.Refresh();
            ShowTab(3);
        }));
    }

    // ruh hali, uyku ve otomatik duruş
    private void BuildMoodSection(DuckUI ui, DuckSettings.Data d)
    {
        ToggleRow(ui, "Ruh hali ve ihtiyaçlar", d.moodFlag, v => d.moodFlag = v);
        ToggleRow(ui, "Ruh haline göre duruş", d.autoPoseFlag, v => d.autoPoseFlag = v);
        SliderRow(ui, "Uykuya dalma (dk, 0 kapalı)", 0f, 60f, d.sleepMinutes, true, v => v.ToString("0"), v => d.sleepMinutes = v);
        DuckMood m = DuckMood.Instance;
        if (m != null) Note(ui, "Şu an: " + m.Current + "   açlık " + m.Hunger.ToString("0.00") + "   sevgi " + m.Affection.ToString("0.00") + "   enerji " + m.Energy.ToString("0.00"), ui.Dim);
    }

    ////////////////////// sistem sekmesi

    /// <summary>
    /// kare hızı modu, arayüz ölçeği, monitör ve görev çubuğu
    /// </summary>
    private void BuildSystemTab(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        ChoiceRow(ui, "Performans modu", perfNames, d.perfMode, i => d.perfMode = i);
        SliderRow(ui, "Etkin fps", 15f, 144f, d.activeFps, true, v => v.ToString("0"), v => d.activeFps = (int)v);
        SliderRow(ui, "Boşta fps", 10f, 60f, d.idleFps, true, v => v.ToString("0"), v => d.idleFps = (int)v);
        if (DuckPerformance.Instance != null) Note(ui, "Şu an hedef: " + DuckPerformance.Instance.Target + " fps", ui.Dim);
        SliderRow(ui, "Arayüz ölçeği", .6f, 2f, d.uiScale, false, v => v.ToString("0.00"), v => d.uiScale = v);
        DuckScreen sc = DuckScreen.Instance;
        int count = sc != null ? sc.MonitorCount : 1;
        string[] names = new string[count];
        for (int i = 0; i < count; i++) names[i] = "Monitör " + (i + 1);
        if (count > 1) ChoiceRow(ui, "Monitör", names, Mathf.Clamp(d.monitor, 0, count - 1), i => d.monitor = i);
        ToggleRow(ui, "Görev çubuğunun üstünde yürü", d.workAreaFlag, v => d.workAreaFlag = v);
    }

    ////////////////////// tanılama sekmesi

    private void BuildDiagTab(DuckUI ui)
    {
        DuckDiagnostics dg = DuckDiagnostics.Instance;
        if (dg == null)
        {
            Note(ui, "Tanılama sistemi çalışmıyor.", ui.Dim);
            diagLabel = null;
            return;
        }
        diagLabel = Note(ui, dg.Report(), ui.Text);
        nextDiag = Time.unscaledTime + diagRefreshSec;
        ButtonRow(ui, ("Log klasörünü aç", () => OpenFolder(System.IO.Path.GetDirectoryName(dg.LogPath))), ("Raporu kopyala", () => GUIUtility.systemCopyBuffer = dg.Report()), ("Yenile", () => ShowTab(5)));
    }

    private void BuildGeneralTab(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        DuckAvatar av = duck != null ? duck.Avatar : null;
        if (av != null && av.HasModel) BuildLookSection(ui, d, av);
        BuildMoodSection(ui, d);
        BuildKnowledgeSection(ui, d);
        ToggleRow(ui, "Müzik çalarken dans et", d.danceFlag, v => d.danceFlag = v);
        SliderRow(ui, "Elle dans hızı (bpm)", 60f, 180f, d.manualBpm, true, v => v.ToString("0"), v => d.manualBpm = v);
        ToggleRow(ui, "Sohbette portre göster", d.portraitFlag, v => d.portraitFlag = v);
        ToggleRow(ui, "Kendiliğinden konuş", d.talkFlag, v => d.talkFlag = v);
        SliderRow(ui, "En kısa aralık (sn)", 20f, 900f, d.talkMin, true, v => v.ToString("0"), v => d.talkMin = Mathf.Min(v, d.talkMax));
        SliderRow(ui, "En uzun aralık (sn)", 20f, 900f, d.talkMax, true, v => v.ToString("0"), v => d.talkMax = Mathf.Max(v, d.talkMin));
        ToggleRow(ui, "Cümleyi yapay zeka kursun", d.talkLlmFlag, v => d.talkLlmFlag = v);
        Note(ui, "Model ve ses dosyaları: " + DuckModels.Dir(), ui.Dim);
        Note(ui, "Ayarlar, sohbetler ve hafıza: " + Application.persistentDataPath, ui.Dim);
        ButtonRow(ui, ("Models klasörünü aç", () => OpenFolder(DuckModels.Dir())), ("Veri klasörünü aç", () => OpenFolder(Application.persistentDataPath)));
    }
}
