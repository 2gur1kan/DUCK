using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// duck arayüzlerinin ortak zemini: tek canvas, yazı tipi, renkler ve kodla arayüz üreten yardımcılar
/// - sahnede bir kez durur, balon, menü ve sohbet buradan üretir
/// - mevcut yazı tipi atlasında Türkçe karakter yok, bu yüzden kaynak ttf'ten dinamik atlas üretilir
/// </summary>
public class DuckUI : MonoBehaviour
{
    public static DuckUI Instance;

    [Header("Req :")]
    [SerializeField] private Font sourceFont; // dinamik atlas için ttf
    [SerializeField] private TMP_FontAsset fallbackFont; // ttf yoksa kullanılır

    [Header("Canvas")]
    [SerializeField] private float uiScale = 1f;
    [SerializeField] private int sortingOrder = 50;
    [SerializeField] private bool autoScaleFlag = true; // ekran yüksekliğine göre ölçekle (4K'da küçük kalmasın)
    [SerializeField] private float refHeight = 1080f;
    [SerializeField] private float autoMin = .75f;
    [SerializeField] private float autoMax = 3f;
    [SerializeField] private float minUserScale = .1f;

    [Header("Look")]
    [SerializeField] private int cornerRadius = 14;
    [SerializeField] private float fontSize = 20f;
    [SerializeField] private float labelPad = 10f;
    [SerializeField] private float hoverTint = .82f; // üzerine gelince rengin koyulaşma çarpanı
    [SerializeField] private float selectedAlpha = .35f;
    [SerializeField] private float scrollSpeed = 30f;
    [SerializeField] private float sliderThickness = 8f;
    [SerializeField] private float handleWidth = 18f;
    [SerializeField] private float valueWidth = 90f; // kaydırıcının yanındaki değer yazısı genişliği
    [SerializeField] private float toggleSize = 28f;
    [SerializeField] private float toggleInset = 5f;
    [SerializeField] private Color panelColor = new Color(.11f, .12f, .16f, .97f);
    [SerializeField] private Color panelAltColor = new Color(.17f, .19f, .25f, 1f);
    [SerializeField] private Color accentColor = new Color(1f, .8f, .1f, 1f);
    [SerializeField] private Color textColor = new Color(.95f, .95f, .95f, 1f);
    [SerializeField] private Color textOnAccentColor = new Color(.1f, .1f, .1f, 1f);
    [SerializeField] private Color dimColor = new Color(.6f, .63f, .7f, 1f);

    private TMP_FontAsset font;
    private RectTransform canvasRect;
    private Sprite roundedSprite;
    private CanvasScaler scaler;
    private float curScale = 1f;
    private int lastScreenH;

    // başka sınıfların okuması için tek satır property'ler
    public RectTransform CanvasRect { get => canvasRect; }
    public float Scale { get => curScale; }
    public float FontSize { get => fontSize; }
    public float LabelPad { get => labelPad; }
    public Color Panel { get => panelColor; }
    public Color PanelAlt { get => panelAltColor; }
    public Color Accent { get => accentColor; }
    public Color Text { get => textColor; }
    public Color Dim { get => dimColor; }
    public Color Selected { get => new Color(accentColor.r, accentColor.g, accentColor.b, selectedAlpha); }
    public Vector2 CanvasSize { get => new Vector2(Screen.width, Screen.height) / curScale; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(gameObject);
            return;
        }
        if (sourceFont != null) font = TMP_FontAsset.CreateFontAsset(sourceFont);
        if (font == null) font = fallbackFont;
        BuildCanvas();
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += RefreshScale;
        if (EventSystem.current == null) new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
    }

    private void BuildCanvas()
    {
        GameObject go = new GameObject("DuckCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        Canvas gg = go.GetComponent<Canvas>();
        gg.renderMode = RenderMode.ScreenSpaceOverlay;
        gg.sortingOrder = sortingOrder;
        scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        canvasRect = go.GetComponent<RectTransform>();
        RefreshScale();
    }

    private void Update()
    {
        if (Screen.height != lastScreenH) RefreshScale();
    }

    /// <summary>
    /// ölçek = temel ölçek x ekran yüksekliğine göre otomatik x kullanıcının ayardaki çarpanı
    /// </summary>
    private void RefreshScale()
    {
        float user = DuckSettings.Instance != null ? DuckSettings.Instance.Value.uiScale : 1f;
        float auto = autoScaleFlag ? Mathf.Clamp(Screen.height / refHeight, autoMin, autoMax) : 1f;
        curScale = uiScale * auto * Mathf.Max(user, minUserScale);
        lastScreenH = Screen.height;
        if (scaler != null) scaler.scaleFactor = curScale;
    }

    ////////////////////// yerleşim yardımcıları

    public static void Place(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        rt.anchorMin = aMin;
        rt.anchorMax = aMax;
        rt.offsetMin = oMin;
        rt.offsetMax = oMax;
    }

    // ebeveynini kenar boşluklarıyla doldurur
    public static void Fit(RectTransform rt, float l, float b, float r, float t) => Place(rt, Vector2.zero, Vector2.one, new Vector2(l, b), new Vector2(-r, -t));

    public RectTransform NewRect(Transform parent, string name)
    {
        RectTransform gg = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        gg.SetParent(parent, false);
        return gg;
    }

    // çocukları hemen listeden çıkarıp yok eder (layout bir kare bekletmesin)
    public void Clear(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform gg = parent.GetChild(i);
            gg.SetParent(null, false);
            Destroy(gg.gameObject);
        }
    }

    ////////////////////// eleman üreticileri

    /// <summary>
    /// yuvarlak köşeli renkli kutu
    /// </summary>
    public Image Box(Transform parent, string name, Color color, bool raycast = true)
    {
        Image gg = NewRect(parent, name).gameObject.AddComponent<Image>();
        gg.sprite = Rounded;
        gg.type = Image.Type.Sliced;
        gg.color = color;
        gg.raycastTarget = raycast;
        return gg;
    }

    public TextMeshProUGUI Label(Transform parent, string text, float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        TextMeshProUGUI gg = NewRect(parent, "Label").gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) gg.font = font;
        gg.text = text;
        gg.fontSize = size;
        gg.color = color;
        gg.alignment = align;
        gg.raycastTarget = false;
        return gg;
    }

    public Button MakeButton(Transform parent, string text, Action onClick, bool accent = false, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        Image img = Box(parent, text, accent ? accentColor : panelAltColor);
        Button gg = img.gameObject.AddComponent<Button>();
        gg.targetGraphic = img;
        ColorBlock cb = gg.colors;
        cb.highlightedColor = new Color(hoverTint, hoverTint, hoverTint, 1f);
        cb.selectedColor = Color.white;
        cb.pressedColor = new Color(hoverTint * hoverTint, hoverTint * hoverTint, hoverTint * hoverTint, 1f);
        gg.colors = cb;
        if (onClick != null) gg.onClick.AddListener(() => onClick());
        TextMeshProUGUI lb = Label(img.transform, text, fontSize, accent ? textOnAccentColor : textColor, align);
        Fit(lb.rectTransform, labelPad, 2f, labelPad, 2f);
        return gg;
    }

    /// <summary>
    /// tek satırlık yazı alanı, enter ile onSubmit çalışır
    /// </summary>
    public TMP_InputField MakeInput(Transform parent, string placeholder, Action<string> onSubmit, bool multiline = false)
    {
        Image img = Box(parent, "Input", panelAltColor);
        RectTransform vp = NewRect(img.transform, "Viewport");
        Fit(vp, labelPad, 4f, labelPad, 4f);
        vp.gameObject.AddComponent<RectMask2D>();
        TextAlignmentOptions align = multiline ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Left;
        TextMeshProUGUI txt = Label(vp, "", fontSize, textColor, align);
        Fit(txt.rectTransform, 0f, 0f, 0f, 0f);
        TextMeshProUGUI ph = Label(vp, placeholder, fontSize, dimColor, align);
        Fit(ph.rectTransform, 0f, 0f, 0f, 0f);
        ph.fontStyle = FontStyles.Italic;
        img.gameObject.SetActive(false); // bileşenler bağlanmadan çalışmasın
        TMP_InputField gg = img.gameObject.AddComponent<TMP_InputField>();
        gg.textViewport = vp;
        gg.textComponent = txt;
        gg.placeholder = ph;
        gg.targetGraphic = img;
        gg.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
        if (font != null) gg.fontAsset = font;
        if (onSubmit != null) gg.onSubmit.AddListener(ss => onSubmit(ss));
        img.gameObject.SetActive(true);
        return gg;
    }

    /// <summary>
    /// dikey kayan liste, content içine çocuk eklenince kendiliğinden uzar
    /// </summary>
    public ScrollRect MakeScroll(Transform parent, out RectTransform content, Color bg, float spacing = 0f)
    {
        Image img = Box(parent, "Scroll", bg); // fare tekerleği için raycast hedefi gerekir
        img.gameObject.AddComponent<RectMask2D>();
        ScrollRect gg = img.gameObject.AddComponent<ScrollRect>();
        content = NewRect(img.transform, "Content");
        content.pivot = new Vector2(.5f, 1f);
        Place(content, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);
        VerticalLayoutGroup vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.childControlWidth = true;
        vl.childControlHeight = true;
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;
        vl.spacing = spacing;
        vl.padding = new RectOffset((int)labelPad, (int)labelPad, (int)labelPad, (int)labelPad);
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        gg.content = content;
        gg.viewport = img.rectTransform;
        gg.horizontal = false;
        gg.vertical = true;
        gg.movementType = ScrollRect.MovementType.Clamped;
        gg.scrollSensitivity = scrollSpeed;
        return gg;
    }

    /// <summary>
    /// ayar satırı: solda etiket, sağda kontrol alanı (dönen alana kontrol eklenir)
    /// </summary>
    public RectTransform Row(Transform parent, string label, float height, float labelFraction = .42f)
    {
        RectTransform row = NewRect(parent, label);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        TextMeshProUGUI lb = Label(row, label, fontSize, textColor);
        Place(lb.rectTransform, Vector2.zero, new Vector2(labelFraction, 1f), Vector2.zero, Vector2.zero);
        RectTransform area = NewRect(row, "Control");
        Place(area, new Vector2(labelFraction, 0f), Vector2.one, new Vector2(labelPad, 2f), new Vector2(0f, -2f));
        return area;
    }

    /// <summary>
    /// kaydırıcı, yanında biçimlenmiş değer yazısı gösterir; parent alanını doldurur
    /// </summary>
    public Slider MakeSlider(Transform parent, float min, float max, float value, bool whole, Func<float, string> format, Action<float> onChange, bool showValue = true)
    {
        RectTransform root = NewRect(parent, "Slider");
        Fit(root, 0f, 0f, 0f, 0f);
        TextMeshProUGUI val = Label(root, "", fontSize, dimColor, TextAlignmentOptions.Right);
        Place(val.rectTransform, new Vector2(1f, 0f), Vector2.one, new Vector2(-valueWidth, 0f), Vector2.zero);
        val.gameObject.SetActive(showValue);
        RectTransform sl = NewRect(root, "Track");
        Place(sl, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(showValue ? -(valueWidth + labelPad) : 0f, 0f));
        Image bg = Box(sl, "Background", panelAltColor);
        Place(bg.rectTransform, new Vector2(0f, .5f), new Vector2(1f, .5f), new Vector2(0f, -sliderThickness / 2f), new Vector2(0f, sliderThickness / 2f));
        RectTransform fillArea = NewRect(sl, "Fill Area");
        Place(fillArea, new Vector2(0f, .5f), new Vector2(1f, .5f), new Vector2(handleWidth / 2f, -sliderThickness / 2f), new Vector2(-handleWidth / 2f, sliderThickness / 2f));
        Image fill = Box(fillArea, "Fill", accentColor, false);
        Place(fill.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(handleWidth, 0f));
        RectTransform handleArea = NewRect(sl, "Handle Slide Area");
        Fit(handleArea, handleWidth / 2f, 0f, handleWidth / 2f, 0f);
        Image handle = Box(handleArea, "Handle", textColor);
        Place(handle.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, new Vector2(handleWidth, 0f));
        Slider gg = sl.gameObject.AddComponent<Slider>();
        gg.fillRect = fill.rectTransform;
        gg.handleRect = handle.rectTransform;
        gg.targetGraphic = handle;
        gg.direction = Slider.Direction.LeftToRight;
        gg.minValue = min;
        gg.maxValue = max;
        gg.wholeNumbers = whole;
        gg.SetValueWithoutNotify(value);
        val.text = format(value);
        gg.onValueChanged.AddListener(v =>
        {
            val.text = format(v);
            onChange(v);
        });
        return gg;
    }

    /// <summary>
    /// onay kutusu, sol ortada sabit boyutlu durur
    /// </summary>
    public Toggle MakeToggle(Transform parent, bool value, Action<bool> onChange)
    {
        Image box = Box(parent, "Toggle", panelAltColor);
        RectTransform rt = box.rectTransform;
        rt.anchorMin = new Vector2(0f, .5f);
        rt.anchorMax = new Vector2(0f, .5f);
        rt.pivot = new Vector2(0f, .5f);
        rt.sizeDelta = new Vector2(toggleSize, toggleSize);
        rt.anchoredPosition = Vector2.zero;
        Image check = Box(box.transform, "Check", accentColor, false);
        Fit(check.rectTransform, toggleInset, toggleInset, toggleInset, toggleInset);
        Toggle gg = box.gameObject.AddComponent<Toggle>();
        gg.targetGraphic = box;
        gg.graphic = check;
        gg.SetIsOnWithoutNotify(value);
        gg.onValueChanged.AddListener(v => onChange(v));
        return gg;
    }

    /// <summary>
    /// tıklayınca bir sonraki seçeneğe geçen düğme (açılır liste yerine), parent alanını doldurur
    /// </summary>
    public Button MakeChoice(Transform parent, string[] options, int index, Action<int> onChange)
    {
        int cur = Mathf.Clamp(index, 0, options.Length - 1);
        Button gg = MakeButton(parent, options[cur] + "  >", null);
        Fit(gg.GetComponent<RectTransform>(), 0f, 0f, 0f, 0f);
        TextMeshProUGUI lb = gg.GetComponentInChildren<TextMeshProUGUI>();
        gg.onClick.AddListener(() =>
        {
            cur = (cur + 1) % options.Length;
            lb.text = options[cur] + "  >";
            onChange(cur);
        });
        return gg;
    }

    ////////////////////// yuvarlak köşe sprite'ı

    private Sprite Rounded
    {
        get
        {
            if (roundedSprite == null) roundedSprite = MakeRounded();
            return roundedSprite;
        }
    }

    /// <summary>
    /// kod ile yuvarlak köşeli 9-slice sprite üretir (dosya gerekmez)
    /// </summary>
    private Sprite MakeRounded()
    {
        int size = cornerRadius * 2 + 2;
        float half = size / 2f;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(Mathf.Abs(x + .5f - half) - (half - cornerRadius), 0f);
                float dy = Mathf.Max(Mathf.Abs(y + .5f - half) - (half - cornerRadius), 0f);
                float a = Mathf.Clamp01(cornerRadius - Mathf.Sqrt(dx * dx + dy * dy) + .5f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        }
        tex.Apply();
        Vector4 border = new Vector4(cornerRadius, cornerRadius, cornerRadius, cornerRadius);
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect, border);
    }
}
