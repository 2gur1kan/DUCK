using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

/// <summary>
/// duck'ın ihtiyaçları ve ruh hali: açlık, sevgi, enerji zamanla değişir, okşama ve yemekle düzelir
/// - ruh hali duruş (pose) seçer: Normal, Mutlu, Üzgün, Uykulu, Aç (veritabanında o isimde duruş varsa)
/// - kullanıcı bilgisayarda boş kalınca (Windows'un son giriş zamanı) duck uykuya dalar, hareket edince uyanıp selamlar
/// - açılışta ve uyanınca saate göre selam verir, çok aç ya da yalnız kalınca ara sıra söylenir
/// - değerler ayarlar dosyasında saklanır, program kapalıyken geçen süre de (sınırlı) hesaba katılır
/// </summary>
public class DuckMood : MonoBehaviour
{
    public static DuckMood Instance;

    public enum Mood { Normal, Happy, Sad, Sleepy, Hungry }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [Header("Req :")]
    [SerializeField] private CController duck; // boşsa sahnede aranır

    [Header("Needs")]
    [SerializeField] private float tickSec = 5f;
    [SerializeField] private float hungerHours = 4f; // aç kalarak 0'dan 1'e çıkma süresi
    [SerializeField] private float affectionHours = 6f; // sevginin 1'den 0'a düşme süresi
    [SerializeField] private float tireHours = 8f;
    [SerializeField] private float restMinutes = 30f; // uykuda enerjinin 0'dan 1'e dolma süresi
    [SerializeField] private float offlineMaxHours = 6f; // kapalıyken sayılacak en uzun süre
    [SerializeField] private float saveSec = 60f;
    [SerializeField] private float feedAmount = .4f;
    [SerializeField] private float petAmount = .15f;
    [SerializeField] private float smallAmount = .03f; // sohbet, selam gibi küçük ilgi

    [Header("Mood")]
    [SerializeField] private float hungryAt = .8f;
    [SerializeField] private float sadAt = .2f;
    [SerializeField] private float happyAt = .8f;
    [SerializeField] private float sleepyAt = .2f;
    [SerializeField] private float wakeIdleSec = 3f; // boşta kalma süresi bunun altına inince uyanır

    [Header("Poses")]
    [SerializeField] private string poseNormal = "Normal";
    [SerializeField] private string poseHappy = "Mutlu";
    [SerializeField] private string poseSad = "Üzgün";
    [SerializeField] private string poseSleepy = "Uykulu";
    [SerializeField] private string poseHungry = "Aç";

    [Header("Lines")]
    [SerializeField] private float greetDelay = 4f;
    [SerializeField] private float complainSec = 600f; // aynı şikâyet arasındaki en kısa süre
    [SerializeField] private float zzzSec = 45f;
    [SerializeField] private string zzzText = "Zzz...";
    [SerializeField] private string[] morningLines = { "Günaydın! Bugün neler yapıyoruz vak?", "Günaydın! Kahveni içtin mi?" };
    [SerializeField] private string[] noonLines = { "Merhaba! Gün nasıl gidiyor?", "Selam! Biraz mola versene vak." };
    [SerializeField] private string[] eveningLines = { "İyi akşamlar! Günün nasıldı?", "Akşam oldu, yorulmuşsundur vak." };
    [SerializeField] private string[] nightLines = { "Hâlâ uyumadın mı? Geç oldu vak.", "Gece kuşu musun sen?" };
    [SerializeField] private string[] wakeLines = { "Hı? Ne oldu? Ah, sensin!", "Uyuyakalmışım vak... Hoş geldin!" };
    [SerializeField] private string[] hungerLines = { "Karnım acıktı vak...", "Biraz yem bulunur mu?" };
    [SerializeField] private string[] lonelyLines = { "Beni unuttun galiba...", "Biraz sohbet etsek mi?" };

    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LastInputInfo info);

    private DuckSettings.Data d;
    private DuckAvatar avatar;
    private ChatInterface chat;
    private float nextTick;
    private float nextSave;
    private float lastComplain = -1000f;
    private float lastZzz;
    private float greetAt;
    private bool greeted;
    private bool sleeping;
    private bool forced; // sohbetten "uyu" denince, uyanma komutuna ya da herhangi bir mesaja kadar uyur
    private Mood mood = Mood.Normal;

    public Mood Current { get => mood; }
    public bool Sleeping { get => sleeping; }
    public bool Forced { get => forced; }
    public float Hunger { get => d != null ? d.hunger : 0f; }
    public float Affection { get => d != null ? d.affection : 0f; }
    public float Energy { get => d != null ? d.energy : 0f; }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else Destroy(this);
    }

    private void Start()
    {
        if (DuckSettings.Instance == null) return;
        d = DuckSettings.Instance.Value;
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (duck != null) avatar = duck.Avatar;
        chat = FindFirstObjectByType<ChatInterface>();
        CatchUp();
        greetAt = Time.unscaledTime + greetDelay;
        lastZzz = Time.unscaledTime;
        Evaluate();
    }

    private void OnDestroy()
    {
        if (d != null && DuckSettings.Instance != null) DuckSettings.Instance.Touch();
    }

    private void Update()
    {
        if (d == null || duck == null) return;
        if (!d.moodFlag)
        {
            forced = false;
            if (sleeping) WakeUp(false);
            return;
        }
        UpdateSleep(IdleSeconds());
        if (!greeted && Time.unscaledTime >= greetAt && CanSpeak) Greet(morningLines, noonLines, eveningLines, nightLines);
        if (Time.unscaledTime < nextTick) return;
        nextTick = Time.unscaledTime + tickSec;
        Tick(tickSec);
    }

    ////////////////////// ihtiyaçlar

    // program kapalıyken geçen süreyi (üst sınırla) ihtiyaçlara yansıtır
    private void CatchUp()
    {
        if (d.moodTicks <= 0) return;
        float sec = (float)(System.DateTime.UtcNow - new System.DateTime(d.moodTicks)).TotalSeconds;
        Decay(Mathf.Clamp(sec, 0f, offlineMaxHours * 3600f), false);
    }

    private void Decay(float dt, bool resting)
    {
        d.hunger = Mathf.Clamp01(d.hunger + dt / (hungerHours * 3600f));
        d.affection = Mathf.Clamp01(d.affection - dt / (affectionHours * 3600f));
        d.energy = Mathf.Clamp01(d.energy + (resting ? dt / (restMinutes * 60f) : -dt / (tireHours * 3600f)));
    }

    private void Tick(float dt)
    {
        Decay(dt, sleeping);
        d.moodTicks = System.DateTime.UtcNow.Ticks;
        Evaluate();
        Complain();
        if (sleeping) ZzzBubble();
        if (Time.unscaledTime < nextSave) return;
        nextSave = Time.unscaledTime + saveSec;
        DuckSettings.Instance.Touch(); // sessiz kayıt, diğer bileşenler uyarılmaz
    }

    /// <summary>
    /// etkileşim ihtiyaçlara yansır: yemek açlığı, okşama sevgiyi, diğerleri küçük bir ilgi sağlar
    /// </summary>
    public void Interacted(DuckAnim anim)
    {
        if (d == null) return;
        if (anim == DuckAnim.Eat) d.hunger = Mathf.Clamp01(d.hunger - feedAmount);
        else if (anim == DuckAnim.Pet) d.affection = Mathf.Clamp01(d.affection + petAmount);
        else d.affection = Mathf.Clamp01(d.affection + smallAmount);
        Evaluate();
        bool happy = anim == DuckAnim.Eat || anim == DuckAnim.Pet;
        if (happy && DuckFace.Instance != null) DuckFace.Instance.React(DuckEmotion.Happy);
    }

    /// <summary>
    /// sohbetten uyutma: boşta kalma süresine bakmadan uyur, Wake() ile uyanır
    /// </summary>
    public void ForceSleep()
    {
        if (d == null) return;
        forced = true;
        if (!sleeping) FallAsleep();
    }

    public void Wake()
    {
        forced = false;
        if (sleeping) WakeUp(false);
    }

    // sohbette gösterilen kısa durum cümlesi
    public string Status()
    {
        string word = mood == Mood.Happy ? "mutlu" : mood == Mood.Sad ? "biraz üzgün" : mood == Mood.Sleepy ? "uykulu" : mood == Mood.Hungry ? "aç" : "iyi";
        return "Açlık %" + (int)(Hunger * 100f) + ", sevgi %" + (int)(Affection * 100f) + ", enerji %" + (int)(Energy * 100f) + ". Şu an kendimi " + word + " hissediyorum.";
    }

    // sohbet etmek küçük bir ilgidir
    public void Chatted() => Interacted(DuckAnim.Wave);

    ////////////////////// ruh hali

    private Mood Decide()
    {
        if (sleeping || d.energy < sleepyAt) return Mood.Sleepy;
        if (d.hunger > hungryAt) return Mood.Hungry;
        if (d.affection < sadAt) return Mood.Sad;
        return d.affection > happyAt && d.hunger < .5f ? Mood.Happy : Mood.Normal;
    }

    // ruh hali değişince otomatik duruş açıksa o isimdeki duruşa geçer
    private void Evaluate()
    {
        Mood m = Decide();
        if (m == mood) return;
        mood = m;
        if (d.autoPoseFlag && avatar != null) avatar.SetPose(PoseFor(m));
    }

    private string PoseFor(Mood m)
    {
        if (m == Mood.Happy) return poseHappy;
        if (m == Mood.Sad) return poseSad;
        if (m == Mood.Sleepy) return poseSleepy;
        return m == Mood.Hungry ? poseHungry : poseNormal;
    }

    ////////////////////// uyku

    /// <summary>
    /// Windows'un son giriş zamanından boşta kalma süresi (saniye)
    /// </summary>
    private float IdleSeconds()
    {
        LastInputInfo info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf(typeof(LastInputInfo)) };
        if (!GetLastInputInfo(ref info)) return 0f;
        uint ms = (uint)System.Environment.TickCount - info.dwTime; // uint farkı taşmayı da doğru hesaplar
        return ms / 1000f;
    }

    // uzun süre boş kalınca uyur; müzik, dans ya da sohbet varken uyumaz; hareket edince uyanır
    private void UpdateSleep(float idle)
    {
        if (forced)
        {
            if (duck.Dragging) Wake(); // duck'a dokununca uyanır
            return;
        }
        bool busy = duck.Dancing || (DuckMusic.Instance != null && DuckMusic.Instance.Playing);
        bool should = d.sleepMinutes > 0f && idle >= d.sleepMinutes * 60f && !busy;
        if (!sleeping && should) FallAsleep();
        else if (sleeping && idle < wakeIdleSec) WakeUp(true);
    }

    private void FallAsleep()
    {
        sleeping = true;
        duck.Sleeping = true;
        lastZzz = Time.unscaledTime;
        Evaluate();
    }

    private void WakeUp(bool greet)
    {
        sleeping = false;
        duck.Sleeping = false;
        Evaluate();
        if (greet) duck.Say(Pick(wakeLines));
    }

    // uyurken ara sıra "Zzz" balonu (seslendirilmez)
    private void ZzzBubble()
    {
        if (Time.unscaledTime - lastZzz < zzzSec || SpeechBubble.Instance == null) return;
        lastZzz = Time.unscaledTime;
        SpeechBubble.Instance.Show(zzzText, false);
    }

    ////////////////////// konuşma

    // başka bir şey söylemiyor, sürüklenmiyor, uyumuyor ve sohbet kapalıysa konuşabilir
    private bool CanSpeak
    {
        get
        {
            if (duck.Dragging || duck.Sleeping) return false;
            if (chat != null && chat.IsOpen) return false;
            return SpeechBubble.Instance == null || !SpeechBubble.Instance.Visible;
        }
    }

    private void Greet(string[] morning, string[] noon, string[] evening, string[] night)
    {
        greeted = true;
        int h = System.DateTime.Now.Hour;
        string[] lines = h >= 5 && h < 11 ? morning : h >= 11 && h < 17 ? noon : h >= 17 && h < 22 ? evening : night;
        duck.Say(Pick(lines));
    }

    // çok aç ya da yalnızsa, aralık dolmuşsa ve rahatsız etmiyorsa söylenir
    private void Complain()
    {
        if (sleeping || !CanSpeak || Time.unscaledTime - lastComplain < complainSec) return;
        if (mood != Mood.Hungry && mood != Mood.Sad) return;
        lastComplain = Time.unscaledTime;
        duck.Say(Pick(mood == Mood.Hungry ? hungerLines : lonelyLines));
    }

    private string Pick(string[] list) => list.Length == 0 ? "" : list[Random.Range(0, list.Length)];
}
