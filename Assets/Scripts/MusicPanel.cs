using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// duck'ın yanında duran küçük müzik çalar penceresi
/// - duck'ı yandan takip eder, ekran dışına taşmaz
/// - çal / duraklat, önceki / sonraki, ilerleme, ses, karışık, tekrar, dans ayarı, parça listesi
/// - "Varsayılan uygulamada aç" parçayı Windows'un varsayılan çalarında açar, duck elle dansa geçer
/// </summary>
public class MusicPanel : MonoBehaviour
{
    [Header("Req :")]
    [SerializeField] private CController duck; // boşsa sahnede aranır

    [Header("Layout")]
    [SerializeField] private float panelWidth = 340f;
    [SerializeField] private float rowHeight = 34f;
    [SerializeField] private float listHeight = 170f;
    [SerializeField] private float sideGap = 70f; // duck'ın yanından boşluk (ekran birimi)
    [SerializeField] private Vector2 anchorOffset = new Vector2(0f, .6f); // duck köküne göre dünya birimi
    [SerializeField] private float screenMargin = 12f;
    [SerializeField] private float rowGap = 4f;

    [Header("Text")]
    [SerializeField] private string idleTitle = "Müzik çalar";
    [SerializeField] private string[] repeatNames = { "kapalı", "liste", "tek parça" };
    [SerializeField] private string emptyText = "Models/Music klasörüne mp3, wav ya da ogg bırak.";

    private DuckMusic music;
    private DuckSettings settings;
    private RectTransform root;
    private RectTransform listContent;
    private RectTransform progressRect;
    private GameObject listObject;
    private Slider progress;
    private TextMeshProUGUI titleLabel;
    private TextMeshProUGUI timeLabel;
    private TextMeshProUGUI playLabel;
    private Camera cam;
    private bool isOpen;

    public bool IsOpen { get => isOpen; }

    ////////////////////// unity fonksiyonları

    private void Start()
    {
        DuckUI ui = DuckUI.Instance;
        music = DuckMusic.Instance;
        settings = DuckSettings.Instance;
        if (ui == null || music == null) return;
        cam = Camera.main;
        if (duck == null) duck = FindFirstObjectByType<CController>();
        Build(ui);
        music.Changed += OnChanged;
        root.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (music != null) music.Changed -= OnChanged;
    }

    // açık değilse açar (komutlar için)
    public void Show()
    {
        if (!isOpen) Toggle();
    }

    public void Toggle()
    {
        if (root == null) return;
        isOpen = !isOpen;
        root.gameObject.SetActive(isOpen);
        if (isOpen) RefreshList();
    }

    private void OnChanged()
    {
        if (isOpen) RefreshList();
    }

    ////////////////////// kurulum

    private void Build(DuckUI ui)
    {
        root = ui.Box(ui.CanvasRect, "MusicPanel", ui.Panel).rectTransform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(0f, .5f);
        root.sizeDelta = new Vector2(panelWidth, 0f);
        VerticalLayoutGroup vl = root.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.childControlWidth = true;
        vl.childControlHeight = true;
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;
        vl.spacing = rowGap;
        vl.padding = new RectOffset((int)ui.LabelPad, (int)ui.LabelPad, (int)ui.LabelPad, (int)ui.LabelPad);
        root.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        BuildTitle(ui);
        timeLabel = ui.Label(root, "", ui.FontSize * .85f, ui.Dim);
        BuildProgress(ui);
        BuildControls(ui);
        BuildOptions(ui);
        listObject = ui.MakeScroll(root, out listContent, ui.PanelAlt, rowGap).gameObject;
        listObject.AddComponent<LayoutElement>().preferredHeight = listHeight;
        listObject.SetActive(false);
    }

    private void BuildTitle(DuckUI ui)
    {
        RectTransform row = ui.NewRect(root, "Title");
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        titleLabel = ui.Label(row, idleTitle, ui.FontSize, ui.Accent);
        DuckUI.Fit(titleLabel.rectTransform, 0f, 0f, rowHeight + rowGap, 0f);
        Button close = ui.MakeButton(row, "X", Toggle);
        DuckUI.Place(close.GetComponent<RectTransform>(), new Vector2(1f, 0f), Vector2.one, new Vector2(-rowHeight, 0f), Vector2.zero);
    }

    private void BuildProgress(DuckUI ui)
    {
        progressRect = ui.NewRect(root, "Progress");
        progressRect.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight * .7f;
        progress = ui.MakeSlider(progressRect, 0f, 1f, 0f, false, v => "", v => music.Seek(v), false);
    }

    private void BuildControls(DuckUI ui)
    {
        RectTransform row = ui.NewRect(root, "Controls");
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        Button[] bs =
        {
            ui.MakeButton(row, "|<", music.Prev),
            ui.MakeButton(row, ">", music.Toggle, true),
            ui.MakeButton(row, ">|", music.Next),
            ui.MakeButton(row, "Dur", music.Stop)
        };
        playLabel = bs[1].GetComponentInChildren<TextMeshProUGUI>();
        for (int i = 0; i < bs.Length; i++)
        {
            float a = (float)i / bs.Length;
            float z = (float)(i + 1) / bs.Length;
            DuckUI.Place(bs[i].GetComponent<RectTransform>(), new Vector2(a, 0f), new Vector2(z, 1f), new Vector2(i == 0 ? 0f : rowGap / 2f, 0f), new Vector2(i == bs.Length - 1 ? 0f : -rowGap / 2f, 0f));
        }
    }

    /// <summary>
    /// ses, dans, karışık, tekrar, liste ve dış uygulama düğmeleri
    /// </summary>
    private void BuildOptions(DuckUI ui)
    {
        DuckSettings.Data d = settings.Value;
        ui.MakeSlider(ui.Row(root, "Ses", rowHeight, .25f), 0f, 100f, d.musicVolume, true, v => v.ToString("0"), v =>
        {
            d.musicVolume = (int)v;
            settings.Apply();
        });
        ui.MakeToggle(ui.Row(root, "Müzikle dans et", rowHeight, .6f), d.danceFlag, v =>
        {
            d.danceFlag = v;
            settings.Apply();
        });
        ui.MakeToggle(ui.Row(root, "Karışık", rowHeight, .6f), d.shuffleFlag, v =>
        {
            d.shuffleFlag = v;
            settings.Apply();
        });
        ui.MakeChoice(ui.Row(root, "Tekrar", rowHeight, .35f), repeatNames, d.repeatMode, i =>
        {
            d.repeatMode = i;
            settings.Apply();
        });
        Row2(ui, ("Liste", ToggleList), ("Klasör", () => System.Diagnostics.Process.Start("explorer.exe", "\"" + DuckModels.Dir("Music") + "\"")), ("Yenile", music.Refresh));
        Row2(ui, ("Varsayılan uygulamada aç", () => music.OpenExternal(music.Index)), ("Elle dans", () => music.SetManualDance(!music.ManualDance)));
    }

    // yan yana eşit genişlikte düğmeler
    private void Row2(DuckUI ui, params (string label, System.Action act)[] items)
    {
        RectTransform row = ui.NewRect(root, "Buttons");
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        for (int i = 0; i < items.Length; i++)
        {
            Button b = ui.MakeButton(row, items[i].label, items[i].act);
            float a = (float)i / items.Length;
            float z = (float)(i + 1) / items.Length;
            DuckUI.Place(b.GetComponent<RectTransform>(), new Vector2(a, 0f), new Vector2(z, 1f), new Vector2(i == 0 ? 0f : rowGap / 2f, 0f), new Vector2(i == items.Length - 1 ? 0f : -rowGap / 2f, 0f));
        }
    }

    private void ToggleList()
    {
        listObject.SetActive(!listObject.activeSelf);
        RefreshList();
    }

    ////////////////////// liste

    private void RefreshList()
    {
        if (listContent == null || !listObject.activeSelf) return;
        DuckUI ui = DuckUI.Instance;
        ui.Clear(listContent);
        if (music.Tracks.Count == 0) ui.Label(listContent, emptyText, ui.FontSize * .85f, ui.Dim);
        for (int i = 0; i < music.Tracks.Count; i++)
        {
            int idx = i;
            Button b = ui.MakeButton(listContent, music.Tracks[i].name.Replace("<", "<\u200B"), () => music.Play(idx), false, TextAlignmentOptions.Left);
            b.image.color = i == music.Index && (music.Playing || music.Loading) ? ui.Selected : ui.PanelAlt;
            b.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        }
    }

    ////////////////////// her kare

    private void Update()
    {
        if (!isOpen || music == null) return;
        string name = music.CurrentName;
        titleLabel.text = music.Loading ? "Yükleniyor..." : name.Length > 0 ? name.Replace("<", "<\u200B") : idleTitle;
        string info = music.Error.Length > 0 ? music.Error : Fmt(music.Position) + " / " + Fmt(music.Length) + "   " + music.Bpm.ToString("0") + " bpm";
        timeLabel.text = info + (music.ManualDance ? "   (elle dans)" : "");
        playLabel.text = music.Playing ? "||" : ">";
        bool dragging = Input.GetMouseButton(0) && RectTransformUtility.RectangleContainsScreenPoint(progressRect, Input.mousePosition);
        if (!dragging) progress.SetValueWithoutNotify(music.Length > 0f ? music.Position / music.Length : 0f);
    }

    /// <summary>
    /// panel duck'ın yanında durur; sağda yer yoksa soluna geçer, ekrandan taşmaz
    /// </summary>
    private void LateUpdate()
    {
        if (!isOpen || duck == null || cam == null) return;
        DuckUI ui = DuckUI.Instance;
        Vector2 at = cam.WorldToScreenPoint((Vector2)duck.transform.position + anchorOffset) / ui.Scale;
        Vector2 canvas = ui.CanvasSize;
        float h = root.rect.height;
        float x = at.x + sideGap;
        if (x + panelWidth > canvas.x - screenMargin) x = at.x - sideGap - panelWidth;
        x = Mathf.Clamp(x, screenMargin, canvas.x - panelWidth - screenMargin);
        float y = Mathf.Clamp(at.y, h / 2f + screenMargin, canvas.y - h / 2f - screenMargin);
        root.anchoredPosition = new Vector2(x, y);
    }

    private string Fmt(float sec) => (int)sec / 60 + ":" + ((int)sec % 60).ToString("00");
}
