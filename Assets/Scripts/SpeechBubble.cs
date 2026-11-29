using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// duck'ın anlık konuşma balonu (sohbet penceresinden bağımsız)
/// - duck'ı takip eder, ekran dışına taşmaz
/// - yazı daktilo gibi açılır, süre dolunca solarak kapanır
/// </summary>
public class SpeechBubble : MonoBehaviour
{
    public static SpeechBubble Instance;

    [Header("Req :")]
    [SerializeField] private CController duck; // boşsa sahnede aranır

    [Header("Layout")]
    [SerializeField] private float maxWidth = 320f;
    [SerializeField] private float minWidth = 90f;
    [SerializeField] private float padding = 14f;
    [SerializeField] private float screenMargin = 12f;
    [SerializeField] private Vector2 headOffset = new Vector2(0f, 1.3f); // duck köküne göre dünya birimi
    [SerializeField] private float tailSize = 16f;
    [SerializeField] private float tailGap = 8f;
    [SerializeField] private float fontSize = 22f;

    [Header("Look")]
    [SerializeField] private Color bubbleColor = new Color(1f, 1f, 1f, .97f);
    [SerializeField] private Color textColor = new Color(.1f, .1f, .12f, 1f);

    [Header("Time")]
    [SerializeField] private float charsPerSec = 35f;
    [SerializeField] private float holdBaseSec = 2f;
    [SerializeField] private float holdPerChar = .05f;
    [SerializeField] private float fadeSec = .35f;

    private const float TailAngle = 45f; // kare döndürülünce ok ucu olur

    private RectTransform root;
    private RectTransform tail;
    private CanvasGroup group;
    private TextMeshProUGUI label;
    private Camera cam;
    private Coroutine routine;
    private Vector2 size;

    public bool Visible { get => root != null && root.gameObject.activeSelf; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        DuckUI ui = DuckUI.Instance;
        if (ui == null) return;
        cam = Camera.main;
        if (duck == null) duck = FindFirstObjectByType<CController>();
        Build(ui);
        root.gameObject.SetActive(false);
    }

    private void Build(DuckUI ui)
    {
        Image bg = ui.Box(ui.CanvasRect, "SpeechBubble", bubbleColor, false);
        root = bg.rectTransform;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.zero;
        root.pivot = new Vector2(.5f, 0f);
        group = bg.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        label = ui.Label(root, "", fontSize, textColor);
        DuckUI.Fit(label.rectTransform, padding, padding, padding, padding);
        tail = ui.Box(root, "Tail", bubbleColor, false).rectTransform;
        tail.anchorMin = new Vector2(.5f, 0f);
        tail.anchorMax = new Vector2(.5f, 0f);
        tail.sizeDelta = new Vector2(tailSize, tailSize);
        tail.localRotation = Quaternion.Euler(0f, 0f, TailAngle);
    }

    ////////////////////// gösterme

    /// <summary>
    /// balonu açar, metin uzunluğuna göre boyutlanır, öncekini keser
    /// </summary>
    public void Show(string text, bool speak = true)
    {
        if (root == null || string.IsNullOrEmpty(text)) return;
        if (routine != null) StopCoroutine(routine);
        root.gameObject.SetActive(true);
        label.text = text;
        label.maxVisibleCharacters = 0;
        Vector2 pv = label.GetPreferredValues(text, maxWidth - padding * 2f, 0f);
        size = new Vector2(Mathf.Max(pv.x + padding * 2f, minWidth), pv.y + padding * 2f);
        root.sizeDelta = size;
        routine = StartCoroutine(Play());
        if (speak && DuckVoice.Instance != null) DuckVoice.Instance.SpeakBubble(text); // ayar açıksa seslendirilir
    }

    // konuşmanın toplam süresi, duck konuşma kilidini buna göre tutar
    public float Duration(string text) => text.Length / charsPerSec + holdBaseSec + text.Length * holdPerChar + fadeSec;

    public void Hide()
    {
        if (routine != null) StopCoroutine(routine);
        routine = null;
        if (root != null) root.gameObject.SetActive(false);
    }

    private IEnumerator Play()
    {
        group.alpha = 1f;
        label.ForceMeshUpdate();
        int total = label.textInfo.characterCount;
        float gg = 0f;
        while (gg < total)
        {
            gg += charsPerSec * Time.deltaTime;
            label.maxVisibleCharacters = (int)gg;
            yield return null;
        }
        label.maxVisibleCharacters = total;
        yield return new WaitForSeconds(holdBaseSec + total * holdPerChar);
        for (float t = 0f; t < fadeSec; t += Time.deltaTime)
        {
            group.alpha = 1f - t / fadeSec;
            yield return null;
        }
        Hide();
    }

    ////////////////////// konum

    /// <summary>
    /// balon duck'ın başının üstünde durur, ekran sınırına çarparsa kayar, ok duck'ı göstermeye devam eder
    /// </summary>
    private void LateUpdate()
    {
        if (!Visible || duck == null || cam == null) return;
        DuckUI ui = DuckUI.Instance;
        Vector2 head = cam.WorldToScreenPoint((Vector2)duck.transform.position + headOffset) / ui.Scale;
        Vector2 canvas = ui.CanvasSize;
        float x = Mathf.Clamp(head.x, size.x / 2f + screenMargin, canvas.x - size.x / 2f - screenMargin);
        float y = Mathf.Clamp(head.y + tailGap, screenMargin, canvas.y - size.y - screenMargin);
        root.anchoredPosition = new Vector2(x, y);
        float limit = size.x / 2f - padding - tailSize;
        tail.anchoredPosition = new Vector2(Mathf.Clamp(head.x - x, -limit, limit), 0f);
    }
}
