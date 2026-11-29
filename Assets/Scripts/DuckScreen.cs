using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// ekran farkındalığı: duvarları görünür alana ve Windows çalışma alanına (görev çubuğu hariç) oturtur, monitör seçimini uygular
/// - sahnedeki 4 duvarın iç yüzü çalışma alanı kenarına hizalanır (16:9 dışındaki ekranlarda da doğru)
/// - görev çubuğu ve konumu değişebilir, bu yüzden periyodik yenilenir
/// - monitör seçimi UniWindowController.monitorToFit ile yapılır
/// </summary>
public class DuckScreen : MonoBehaviour
{
    public static DuckScreen Instance;

    [Header("Walls")]
    [SerializeField] private string topName = "TopBorder";
    [SerializeField] private string bottomName = "BottomBorder";
    [SerializeField] private string leftName = "LeftBorder";
    [SerializeField] private string rightName = "RightBorder";
    [SerializeField] private float refreshSec = 3f;
    [SerializeField] private float moveEpsilon = .02f; // bundan küçük kayma yok sayılır (titreme olmasın)
    [SerializeField] private float monitorSettleSec = .6f; // monitör değişince pencerenin oturması için bekleme

#if !UNITY_EDITOR
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    private const uint MonitorDefaultToNearest = 2;
#endif

    private const int Top = 0;
    private const int Bottom = 1;
    private const int Left = 2;
    private const int Right = 3;

    private Camera cam;
    private float nextRefresh;
    private int lastW;
    private int lastH;
    private bool workAreaFlag = true;

    public Rect WorkRect { get; private set; }

    public int MonitorCount
    {
        get
        {
            try
            {
                return Mathf.Max(Kirurobo.UniWindowController.GetMonitorCount(), 1);
            }
            catch (Exception)
            {
                return 1;
            }
        }
    }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += ApplySettings;
        ApplySettings();
    }

    private void OnDestroy()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed -= ApplySettings;
    }

    private void Update()
    {
        bool sizeChanged = Screen.width != lastW || Screen.height != lastH;
        if (!sizeChanged && Time.unscaledTime < nextRefresh) return;
        lastW = Screen.width;
        lastH = Screen.height;
        nextRefresh = Time.unscaledTime + refreshSec;
        Refresh();
    }

    // ayarlardan çalışma alanı kullanımı ve monitör seçimi
    private void ApplySettings()
    {
        if (DuckSettings.Instance == null) return;
        DuckSettings.Data d = DuckSettings.Instance.Value;
        workAreaFlag = d.workAreaFlag;
        Kirurobo.UniWindowController uw = Kirurobo.UniWindowController.current;
        int idx = Mathf.Clamp(d.monitor, 0, MonitorCount - 1);
        if (uw != null && uw.monitorToFit != idx)
        {
            uw.monitorToFit = idx;
            nextRefresh = Time.unscaledTime + monitorSettleSec;
            return;
        }
        nextRefresh = 0f;
    }

    ////////////////////// duvarlar

    /// <summary>
    /// görünür alandan görev çubuğu paylarını çıkarıp çalışma alanını bulur, duvarların iç yüzünü buna hizalar
    /// </summary>
    public void Refresh()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        float h = cam.orthographicSize;
        Vector2 c = cam.transform.position;
        Rect view = new Rect(c.x - h * cam.aspect, c.y - h, h * 2f * cam.aspect, h * 2f);
        Vector4 ins = workAreaFlag ? InsetsWorld(view.height) : Vector4.zero;
        Rect work = Rect.MinMaxRect(view.xMin + ins.x, view.yMin + ins.w, view.xMax - ins.z, view.yMax - ins.y);
        WorkRect = work;
        bool moved = Fit(bottomName, Bottom, work);
        moved |= Fit(topName, Top, work);
        moved |= Fit(leftName, Left, work);
        moved |= Fit(rightName, Right, work);
        if (moved) Physics2D.SyncTransforms();
    }

    // piksel paylarını dünya birimine çevirir: (sol, üst, sağ, alt)
    private Vector4 InsetsWorld(float viewHeight)
    {
#if UNITY_EDITOR
        return Vector4.zero;
#else
        IntPtr hwnd = GetActiveWindow();
        if (hwnd == IntPtr.Zero) return Vector4.zero;
        IntPtr mon = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        MONITORINFO mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
        if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return Vector4.zero;
        float k = viewHeight / Mathf.Max(mi.rcMonitor.bottom - mi.rcMonitor.top, 1); // pencere monitörü kaplar, piksel başına dünya birimi
        Vector4 px = new Vector4(mi.rcWork.left - mi.rcMonitor.left, mi.rcWork.top - mi.rcMonitor.top, mi.rcMonitor.right - mi.rcWork.right, mi.rcMonitor.bottom - mi.rcWork.bottom);
        return px * k;
#endif
    }

    // duvarın iç yüzünü çalışma alanı kenarına getirir, kaydıysa true
    private bool Fit(string wallName, int side, Rect work)
    {
        GameObject wall = GameObject.Find(wallName);
        Collider2D col = wall != null ? wall.GetComponent<Collider2D>() : null;
        if (col == null) return false;
        Bounds b = col.bounds;
        Vector2 d = Vector2.zero;
        if (side == Bottom) d.y = work.yMin - b.max.y;
        else if (side == Top) d.y = work.yMax - b.min.y;
        else if (side == Left) d.x = work.xMin - b.max.x;
        else d.x = work.xMax - b.min.x;
        if (d.magnitude < moveEpsilon) return false;
        wall.transform.position += (Vector3)d;
        return true;
    }
}
