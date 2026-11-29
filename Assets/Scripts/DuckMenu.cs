using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// duck'a sağ tıklayınca açılan seçenek menüsü
/// - menü ekran sınırının içinde kalır, dışarı tıklayınca ya da Esc ile kapanır
/// - satırlar her açılışta yeniden kurulur (açık/kapalı yazıları güncel kalsın)
/// </summary>
public class DuckMenu : MonoBehaviour
{
    [Header("Req :")]
    [SerializeField] private CController duck;
    [SerializeField] private ChatInterface chat;
    [SerializeField] private DuckMemory memory;
    [SerializeField] private SettingsPanel settingsPanel;
    [SerializeField] private MusicPanel musicPanel;
    [SerializeField] private DuckMusic music;

    [Header("Layout")]
    [SerializeField] private float menuWidth = 260f;
    [SerializeField] private float rowHeight = 38f;
    [SerializeField] private float rowGap = 4f;
    [SerializeField] private float screenMargin = 10f;

    [Header("Lines")]
    [SerializeField] private string[] petLines = { "Vak! Çok hoşuma gitti.", "Biraz daha okşa, lütfen vak.", "Mmm, yumuşacık bir gün.", "Sen en iyisisin vak!" };
    [SerializeField] private string[] waveLines = { "Merhaba! Vak vak!", "Selam sana da!", "Oo, gelen kim!" };
    [SerializeField] private string[] feedLines = { "Nam nam! Çok teşekkürler vak.", "Ekmek var mı yanında?", "Karnım tok, ruhum mutlu!", "Yem günü bayram günü vak." };

    private RectTransform panel;

    public bool IsOpen { get => panel != null && panel.gameObject.activeSelf; }

    ////////////////////// unity fonksiyonları

    private void Start()
    {
        DuckUI ui = DuckUI.Instance;
        if (ui == null) return;
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (chat == null) chat = FindFirstObjectByType<ChatInterface>();
        if (memory == null) memory = FindFirstObjectByType<DuckMemory>();
        if (settingsPanel == null) settingsPanel = FindFirstObjectByType<SettingsPanel>();
        if (musicPanel == null) musicPanel = FindFirstObjectByType<MusicPanel>();
        if (music == null) music = FindFirstObjectByType<DuckMusic>();
        panel = ui.Box(ui.CanvasRect, "DuckMenu", ui.Panel).rectTransform;
        panel.anchorMin = Vector2.zero;
        panel.anchorMax = Vector2.zero;
        panel.pivot = new Vector2(0f, 1f);
        panel.sizeDelta = new Vector2(menuWidth, 0f);
        VerticalLayoutGroup vl = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vl.childControlWidth = true;
        vl.childControlHeight = true;
        vl.childForceExpandWidth = true;
        vl.childForceExpandHeight = false;
        vl.spacing = rowGap;
        vl.padding = new RectOffset((int)rowGap * 2, (int)rowGap * 2, (int)rowGap * 2, (int)rowGap * 2);
        panel.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        panel.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (panel == null || duck == null) return;
        if (IsOpen)
        {
            bool clickOutside = (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)) && !RectTransformUtility.RectangleContainsScreenPoint(panel, Input.mousePosition);
            if (Input.GetKeyDown(KeyCode.Escape) || clickOutside) Close();
            return;
        }
        if (!Input.GetMouseButtonDown(1)) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
        if (duck.IsMouseOver) Open(Input.mousePosition);
    }

    ////////////////////// aç kapat

    /// <summary>
    /// menüyü fare konumunda açar, ekrandan taşarsa içeri kaydırır
    /// </summary>
    private void Open(Vector2 screenPos)
    {
        DuckUI ui = DuckUI.Instance;
        ui.Clear(panel);
        foreach ((string label, System.Action act) item in Items())
        {
            System.Action act = item.act;
            Button b = ui.MakeButton(panel, item.label, () =>
            {
                Close();
                act();
            }, false, TextAlignmentOptions.Left);
            b.gameObject.AddComponent<LayoutElement>().preferredHeight = rowHeight;
        }
        panel.gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(panel);
        Vector2 pos = screenPos / ui.Scale;
        Vector2 canvas = ui.CanvasSize;
        float h = panel.rect.height;
        panel.anchoredPosition = new Vector2(
            Mathf.Clamp(pos.x, screenMargin, canvas.x - menuWidth - screenMargin),
            Mathf.Clamp(pos.y, h + screenMargin, canvas.y - screenMargin));
    }

    private void Close() => panel.gameObject.SetActive(false);

    ////////////////////// satırlar

    private List<(string label, System.Action act)> Items()
    {
        Kirurobo.UniWindowController uw = Kirurobo.UniWindowController.current;
        List<(string label, System.Action act)> gg = new List<(string label, System.Action act)>();
        if (chat != null) gg.Add(("Sohbet et", chat.Open));
        if (memory != null) gg.Add(("Bir şey söyle", memory.SpeakNow));
        gg.Add(("Okşa", () => Interact(DuckAnim.Pet, petLines)));
        gg.Add(("Yemek ver", () => Interact(DuckAnim.Eat, feedLines)));
        gg.Add(("Selam ver", () => Interact(DuckAnim.Wave, waveLines)));
        if (memory != null) gg.Add(("Hakkımda ne biliyorsun?", memory.Recall));
        if (memory != null && chat != null) gg.Add(("Hafızayı yönet", chat.OpenMemory));
        if (musicPanel != null) gg.Add(("Müzik çalar", musicPanel.Toggle));
        if (music != null) gg.Add((music.ManualDance ? "Dansı durdur" : "Dans et", () => music.SetManualDance(!music.ManualDance)));
        if (settingsPanel != null) gg.Add(("Ayarlar", settingsPanel.Open));
        if (uw != null) gg.Add(("Her zaman üstte: " + (uw.isTopmost ? "açık" : "kapalı"), () => uw.isTopmost = !uw.isTopmost));
        gg.Add(("Ses: " + (duck.Muted ? "kapalı" : "açık"), () => duck.Muted = !duck.Muted));
        gg.Add(("Ortaya getir", duck.Recenter));
        gg.Add(("Kapat", Quit));
        return gg;
    }

    // 3D modelde klip varsa oynatır, her durumda cümleyi söyletir
    private void Interact(DuckAnim anim, string[] lines)
    {
        duck.Play(anim);
        if (DuckMood.Instance != null) DuckMood.Instance.Interacted(anim);
        duck.Say(Pick(lines));
    }

    private string Pick(string[] list) => list.Length == 0 ? "" : list[Random.Range(0, list.Length)];

    private void Quit()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}
