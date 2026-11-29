using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// kare hızı yönetimi: masaüstü arkadaşı boştayken düşük fps'te kalır, etkileşimde yükselir
/// - otomatik mod: sürükleme, dans, sohbet, panel, menü, balon ve konuşma varken yüksek fps; sakinleşince gecikmeyle düşük fps
/// - yüksek / tasarruf modlarında sabit fps; vSync kapatılır (hedef kare hızı vSync açıkken uygulanmaz)
/// </summary>
public class DuckPerformance : MonoBehaviour
{
    public static DuckPerformance Instance;

    [Header("Check")]
    [SerializeField] private float checkSec = .25f;
    [SerializeField] private float calmSec = 2f; // etkileşim bittikten sonra düşük fps'e geçme gecikmesi

    private CController duck;
    private ChatInterface chat;
    private SettingsPanel settingsPanel;
    private MusicPanel musicPanel;
    private DuckMenu menu;
    private float nextCheck;
    private float lastActive;
    private int applied = -1;

    public int Target { get => applied; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        duck = FindFirstObjectByType<CController>();
        chat = FindFirstObjectByType<ChatInterface>();
        settingsPanel = FindFirstObjectByType<SettingsPanel>();
        musicPanel = FindFirstObjectByType<MusicPanel>();
        menu = FindFirstObjectByType<DuckMenu>();
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += Reapply;
        Reapply();
    }

    private void OnDestroy()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed -= Reapply;
    }

    private void Update()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + checkSec;
        Apply(Pick());
    }

    private void Reapply()
    {
        applied = -1; // aynı değer olsa da yeniden uygula
        Apply(Pick());
    }

    ////////////////////// seçim

    /// <summary>
    /// moda ve etkinliğe göre hedef fps
    /// </summary>
    private int Pick()
    {
        DuckSettings.Data d = DuckSettings.Instance != null ? DuckSettings.Instance.Value : new DuckSettings.Data();
        if (d.perfMode == 1) return d.activeFps;
        if (d.perfMode == 2) return d.idleFps;
        if (IsActive()) lastActive = Time.unscaledTime;
        return Time.unscaledTime - lastActive < calmSec ? d.activeFps : d.idleFps;
    }

    private bool IsActive()
    {
        if (duck != null && (duck.Dragging || duck.Dancing)) return true;
        if (chat != null && chat.IsOpen) return true;
        if (settingsPanel != null && settingsPanel.IsOpen) return true;
        if (musicPanel != null && musicPanel.IsOpen) return true;
        if (menu != null && menu.IsOpen) return true;
        if (SpeechBubble.Instance != null && SpeechBubble.Instance.Visible) return true;
        return DuckVoice.Instance != null && DuckVoice.Instance.Speaking;
    }

    private void Apply(int fps)
    {
        if (fps == applied) return;
        applied = fps;
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = fps;
    }
}
