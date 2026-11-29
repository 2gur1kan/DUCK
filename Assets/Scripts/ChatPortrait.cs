using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// sohbet penceresindeki duck portresi: ayrı bir kamera, görüntüyü penceredeki bir panele basar
/// - humanoid modelde baştan göbeğe kadar çerçeve; sürükleyince etrafında döner, sağ tuşla yukarı/aşağı kayar, tekerlekle yakınlaşır
/// - sprite görünümde sprite büyütülür (kopyası uzak bir sahnede çizilir, gerçek duck etkilenmez)
/// - tıklayınca (sürüklemeden) duck'ı okşar, çift tıklayınca görüş sıfırlanır
/// - yalnızca sohbet penceresi açıkken çizim yapar
/// </summary>
public class ChatPortrait : MonoBehaviour
{
    [Header("Req :")]
    [SerializeField] private DuckAvatar avatar; // boşsa sahnede aranır
    [SerializeField] private CController duck; // boşsa sahnede aranır

    [Header("Camera")]
    [SerializeField] private float fov = 30f;
    [SerializeField] private float nearClip = .05f;
    [SerializeField] private float farClip = 50f;
    [SerializeField] private Color bgColor = new Color(.12f, .14f, .2f, 1f);
    [SerializeField] private int antiAlias = 4;
    [SerializeField] private int depthBits = 16;
    [SerializeField] private int minPixels = 64; // çok küçük panelde bile geçerli doku boyutu

    [Header("Framing")]
    [SerializeField] private float centerFrac = .76f; // görüş merkezi: model boyunun ayaktan kaçta kaçı (baş-göbek arası)
    [SerializeField] private float frameFrac = .42f; // görüş yüksekliği: model boyunun kesri
    [SerializeField] private float startPitch = 5f;
    [SerializeField] private Vector3 spriteStage = new Vector3(1000f, 1000f, 0f); // sprite kopyasının durduğu uzak nokta
    [SerializeField] private float stageDistance = 10f;
    [SerializeField] private float spriteMargin = 1.15f;

    [Header("Input")]
    [SerializeField] private float orbitSpeed = .4f; // derece / piksel
    [SerializeField] private float pitchMin = -35f;
    [SerializeField] private float pitchMax = 55f;
    [SerializeField] private float panSpeed = .002f; // piksel başına model boyu kesri
    [SerializeField] private float panLimit = .45f;
    [SerializeField] private float zoomStep = .1f;
    [SerializeField] private float zoomMin = .5f;
    [SerializeField] private float zoomMax = 2.5f;
    [SerializeField] private float clickPixels = 6f; // bundan az kıpırdarsa tıklama sayılır
    [SerializeField] private float doubleClickSec = .3f;

    [Header("Text")]
    [SerializeField] private string hint = "Sürükle: döndür   Sağ tuş: yukarı/aşağı   Tekerlek: yakınlaş   Tıkla: okşa";
    [SerializeField] private float hintHeight = 34f;

    private RectTransform rect;
    private RawImage raw;
    private RenderTexture rt;
    private Camera cam;
    private SpriteRenderer clone;
    private bool shown;
    private bool dragging;
    private bool panMode;
    private float dragDistance;
    private float lastClick = -10f;
    private Vector2 lastMouse;
    private Vector2 rtSize;
    private float yaw;
    private float pitch;
    private float zoom = 1f;
    private float panY;

    // tıklama (sürükleme değil) olunca sohbet penceresi duck'a tepki verir
    public event System.Action Poked;

    ////////////////////// kurulum

    private void Start()
    {
        if (avatar == null) avatar = FindFirstObjectByType<DuckAvatar>();
        if (duck == null) duck = FindFirstObjectByType<CController>();
        pitch = startPitch;
    }

    /// <summary>
    /// portre görüntüsünü basacağı paneli bağlar (sohbet penceresi çağırır)
    /// </summary>
    public void Attach(DuckUI ui, RectTransform panel)
    {
        rect = panel;
        raw = ui.NewRect(panel, "View").gameObject.AddComponent<RawImage>();
        DuckUI.Fit(raw.rectTransform, 0f, 0f, 0f, 0f);
        raw.raycastTarget = false;
        TextMeshProUGUI h = ui.Label(panel, hint, ui.FontSize * .7f, ui.Dim, TextAlignmentOptions.Center);
        DuckUI.Place(h.rectTransform, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, hintHeight));
    }

    private void OnDestroy()
    {
        ReleaseRt();
        if (cam != null) Destroy(cam.gameObject);
        if (clone != null) Destroy(clone.gameObject);
    }

    /// <summary>
    /// kamerayı açar / kapatır; kapalıyken hiç çizim yapılmaz
    /// </summary>
    public void Show(bool on)
    {
        shown = on && rect != null && avatar != null;
        if (cam != null) cam.enabled = shown;
        if (!shown && clone != null) clone.gameObject.SetActive(false);
        if (!shown) return;
        EnsureCamera();
        Resize();
        cam.enabled = true;
    }

    public void ResetView()
    {
        yaw = 0f;
        pitch = startPitch;
        zoom = 1f;
        panY = 0f;
    }

    private void EnsureCamera()
    {
        if (cam != null) return;
        cam = new GameObject("DuckPortraitCamera").AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = bgColor;
        cam.nearClipPlane = nearClip;
        cam.farClipPlane = farClip;
        cam.fieldOfView = fov;
        cam.allowHDR = false;
        cam.cullingMask = 1 << avatar.PortraitLayer;
        cam.enabled = false;
    }

    // panel boyutu değişince render dokusunu yeniden kurar (piksel = canvas birimi x ölçek)
    private void Resize()
    {
        Canvas.ForceUpdateCanvases();
        Vector2 size = rect.rect.size * DuckUI.Instance.Scale;
        size = new Vector2(Mathf.Max(size.x, minPixels), Mathf.Max(size.y, minPixels));
        if (rt != null && size == rtSize) return;
        ReleaseRt();
        rtSize = size;
        rt = new RenderTexture((int)size.x, (int)size.y, depthBits) { antiAliasing = antiAlias };
        cam.targetTexture = rt;
        raw.texture = rt;
    }

    private void ReleaseRt()
    {
        if (cam != null) cam.targetTexture = null;
        if (rt == null) return;
        rt.Release();
        Destroy(rt);
        rt = null;
    }

    ////////////////////// her kare

    private void Update()
    {
        if (!shown) return;
        Vector2 m = Input.mousePosition;
        bool inside = RectTransformUtility.RectangleContainsScreenPoint(rect, m);
        if (inside) zoom = Mathf.Clamp(zoom - Input.mouseScrollDelta.y * zoomStep, zoomMin, zoomMax);
        if (!dragging && inside) BeginDrag(m);
        else if (dragging) ContinueDrag(m);
    }

    private void BeginDrag(Vector2 m)
    {
        bool left = Input.GetMouseButtonDown(0);
        if (!left && !Input.GetMouseButtonDown(1) && !Input.GetMouseButtonDown(2)) return;
        dragging = true;
        panMode = !left;
        dragDistance = 0f;
        lastMouse = m;
    }

    /// <summary>
    /// sol tuş: etrafında / aşağı-yukarı döndür (humanoid), sağ ve orta tuş: yukarı-aşağı kaydır
    /// bırakınca kıpırdamadıysa tıklama: okşa, çift tıklama: sıfırla
    /// </summary>
    private void ContinueDrag(Vector2 m)
    {
        bool held = panMode ? Input.GetMouseButton(1) || Input.GetMouseButton(2) : Input.GetMouseButton(0);
        if (held)
        {
            Vector2 delta = m - lastMouse;
            dragDistance += delta.magnitude;
            lastMouse = m;
            if (panMode) panY = Mathf.Clamp(panY + delta.y * panSpeed, -panLimit, panLimit);
            else if (avatar.Active)
            {
                yaw += delta.x * orbitSpeed;
                pitch = Mathf.Clamp(pitch - delta.y * orbitSpeed, pitchMin, pitchMax);
            }
            return;
        }
        dragging = false;
        if (panMode || dragDistance > clickPixels) return;
        if (Time.unscaledTime - lastClick < doubleClickSec) ResetView();
        else Poked?.Invoke();
        lastClick = Time.unscaledTime;
    }

    private void LateUpdate()
    {
        if (!shown || cam == null || avatar == null) return;
        if (rt == null || rect.rect.size * DuckUI.Instance.Scale != rtSize) Resize();
        if (avatar.Active) PoseHumanoid();
        else PoseSprite();
    }

    /// <summary>
    /// merkez: modelin baş-göbek hizası; mesafe, görüş yüksekliği ve fov'dan hesaplanır
    /// </summary>
    private void PoseHumanoid()
    {
        if (clone != null) clone.gameObject.SetActive(false);
        cam.orthographic = false;
        float h = avatar.ModelHeight;
        Vector3 center = avatar.FeetPosition + Vector3.up * h * (centerFrac + panY);
        float dist = h * frameFrac * zoom * .5f / Mathf.Tan(fov * .5f * Mathf.Deg2Rad);
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        cam.transform.SetPositionAndRotation(center - rot * Vector3.forward * dist, rot);
    }

    // sprite kopyası uzak noktada çizilir, gerçek sprite'ın karesini ve yönünü izler
    private void PoseSprite()
    {
        SpriteRenderer live = avatar.LiveSprite;
        if (live == null || live.sprite == null || duck == null) return;
        if (clone == null)
        {
            clone = new GameObject("DuckPortraitSprite").AddComponent<SpriteRenderer>();
            clone.gameObject.layer = avatar.PortraitLayer;
            clone.transform.position = spriteStage;
        }
        clone.gameObject.SetActive(true);
        clone.sprite = live.sprite;
        clone.color = live.color;
        Vector3 ls = live.transform.lossyScale;
        Vector3 scale = new Vector3(Mathf.Sign(duck.transform.localScale.x) * Mathf.Abs(ls.x), Mathf.Abs(ls.y), 1f);
        clone.transform.localScale = scale;
        Bounds b = live.sprite.bounds;
        Vector2 size = new Vector2(b.size.x * Mathf.Abs(scale.x), b.size.y * scale.y);
        cam.orthographic = true;
        cam.orthographicSize = size.y * .5f * spriteMargin * zoom;
        Vector3 center = spriteStage + new Vector3(b.center.x * scale.x, b.center.y * scale.y + panY * size.y, 0f);
        cam.transform.SetPositionAndRotation(center + Vector3.back * stageDistance, Quaternion.identity);
    }
}
