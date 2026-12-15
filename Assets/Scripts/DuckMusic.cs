using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// duck'ın müzik çaları: Models/Music klasöründeki mp3, wav, ogg dosyalarını çalar, ritmini çözümleyip dans ettirir
/// - çalarken bas enerjisinden vuruş (onset) bulunur, aralıklardan tempo (bpm) kestirilir, faz sürekli akar ve vuruşta toparlanır
/// - başka bir uygulamada (Windows varsayılanı) açılan müzik analiz edilemez, bu durumda elle dans sabit tempoyla (metronom) sürer
/// - duck konuşurken müzik kısılır
/// </summary>
public class DuckMusic : MonoBehaviour
{
    public static DuckMusic Instance;

    public class Track
    {
        public string path = "";
        public string name = "";
    }

    [Header("Req :")]
    [SerializeField] private CController duck; // boşsa sahnede aranır

    [Header("Library")]
    [SerializeField] private string[] extensions = { ".mp3", ".wav", ".ogg" };
    [SerializeField] private bool recursiveFlag = true;

    [Header("Beat")]
    [SerializeField] private int spectrumSize = 512; // 2'nin kuvveti olmalı
    [SerializeField] private float bassMaxHz = 200f;
    [SerializeField] private float onsetRatio = 1.4f; // vuruş: anlık bas, ortalamanın kaç katını geçince
    [SerializeField] private float onsetMinEnergy = .05f;
    [SerializeField] private float onsetMinGap = .25f;
    [SerializeField] private float avgSmooth = 2f;
    [SerializeField] private float levelGain = 1.5f; // bas enerjisini 0-1 şiddete ölçekler
    [SerializeField] private float levelSmooth = 6f;
    [SerializeField] private float pulseDecay = 5f;
    [SerializeField, Range(0f, 1f)] private float syncStrength = .3f; // vuruşta fazın tam sayıya çekilme oranı
    [SerializeField] private int bpmHistory = 8;
    [SerializeField] private float bpmMin = 70f;
    [SerializeField] private float bpmMax = 180f;
    [SerializeField] private float metronomeLevel = .8f;

    [Header("Playback")]
    [SerializeField] private float nextDelay = .5f; // başladıktan sonra "bitti mi" kontrolüne geçme gecikmesi
    [SerializeField] private float restartSec = 3f; // "önceki" tuşunda bundan ilerideyse parça başa sarar
    [SerializeField, Range(0f, 1f)] private float titleMatch = .5f; // "X çal" için parça adındaki kelimelerin en az bu kadarı cümlede geçmeli
    [SerializeField] private int minWordLength = 3;
    [SerializeField] private float seekEndGuard = .05f; // sarma parça sonuna taşmasın
    [SerializeField, Range(0f, 1f)] private float duckingVolume = .35f; // duck konuşurken müzik çarpanı
    [SerializeField] private float duckingSpeed = 4f;

    private readonly List<Track> tracks = new List<Track>();
    private readonly List<float> bpmList = new List<float>();
    private AudioSource source;
    private Coroutine loadRoutine;
    private float[] spectrum;
    private int bassBins;
    private int index;
    private bool playingFlag;
    private bool pausedFlag;
    private bool loadingFlag;
    private bool manualFlag;
    private bool danceWanted;
    private bool mutedFlag;
    private float startedAt;
    private float bassAvg;
    private float lastOnset = -1f;
    private float baseVolume = .6f;
    private float curVolume = .6f;
    private int lastBeat;
    private string error = "";

    // oynatıcı paneli bu olayı dinleyip kendini yeniler
    public event System.Action Changed;

    public IReadOnlyList<Track> Tracks { get => tracks; }
    public int Index { get => index; }
    public bool Playing { get => playingFlag && !pausedFlag; }
    public bool Paused { get => playingFlag && pausedFlag; }
    public bool Loading { get => loadingFlag; }
    public bool ManualDance { get => manualFlag; }
    public string Error { get => error; }
    public float Bpm { get; private set; } = 110f;
    public float Phase { get; private set; } // vuruş sayacı, tam sayılarda vuruş denk gelir
    public float Pulse { get; private set; } // her vuruşta 1, sonra sönen
    public float Level { get; private set; } // 0-1 müzik şiddeti
    public float Position { get => source != null && source.clip != null ? source.time : 0f; }
    public float Length { get => source != null && source.clip != null ? source.clip.length : 0f; }
    public string CurrentName { get => index >= 0 && index < tracks.Count && (playingFlag || loadingFlag) ? tracks[index].name : ""; }

    public bool Muted
    {
        get => mutedFlag;
        set
        {
            mutedFlag = value;
            if (source != null) source.mute = value;
        }
    }

    ////////////////////// unity fonksiyonları

    protected void Awake()
    {
        if (Instance == null) Instance = this;
        else
        {
            Destroy(this);
            return;
        }
        source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        spectrum = new float[Mathf.Max(spectrumSize, 64)];
        bassBins = Mathf.Max(1, Mathf.CeilToInt(bassMaxHz / (AudioSettings.outputSampleRate * .5f / spectrum.Length)));
        Refresh();
    }

    private void Start()
    {
        if (duck == null) duck = FindFirstObjectByType<CController>();
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed += ApplySettings;
        ApplySettings();
    }

    private void OnDestroy()
    {
        if (DuckSettings.Instance != null) DuckSettings.Instance.Changed -= ApplySettings;
    }

    private void ApplySettings()
    {
        if (DuckSettings.Instance == null) return;
        DuckSettings.Data d = DuckSettings.Instance.Value;
        baseVolume = Mathf.Clamp01(d.musicVolume / 100f);
        if (!playingFlag && !manualFlag) Bpm = d.manualBpm;
    }

    ////////////////////// kütüphane

    /// <summary>
    /// Models/Music klasörünü (alt klasörler dahil) yeniden tarar
    /// </summary>
    public void Refresh()
    {
        tracks.Clear();
        SearchOption so = recursiveFlag ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        foreach (string f in Directory.GetFiles(DuckModels.Dir("Music"), "*.*", so))
        {
            if (System.Array.IndexOf(extensions, Path.GetExtension(f).ToLowerInvariant()) < 0) continue;
            tracks.Add(new Track { path = f, name = Path.GetFileNameWithoutExtension(f) });
        }
        tracks.Sort((a, b) => string.Compare(a.name, b.name, System.StringComparison.OrdinalIgnoreCase));
        index = Mathf.Clamp(index, 0, Mathf.Max(tracks.Count - 1, 0));
        Changed?.Invoke();
    }

    ////////////////////// oynatma

    public void Play(int i)
    {
        if (tracks.Count == 0) return;
        index = (i % tracks.Count + tracks.Count) % tracks.Count;
        if (loadRoutine != null) StopCoroutine(loadRoutine);
        loadRoutine = StartCoroutine(Load(tracks[index]));
    }

    /// <summary>
    /// dosyayı sıkıştırılmış halde yükler (bellek şişmesin), hazır olunca çalar
    /// </summary>
    private IEnumerator Load(Track t)
    {
        loadingFlag = true;
        playingFlag = false;
        error = "";
        source.Stop();
        Changed?.Invoke();
        using (UnityWebRequest req = UnityWebRequestMultimedia.GetAudioClip(new System.Uri(t.path).AbsoluteUri, TypeOf(t.path)))
        {
            ((DownloadHandlerAudioClip)req.downloadHandler).compressed = true;
            yield return req.SendWebRequest();
            loadingFlag = false;
            AudioClip clip = req.result == UnityWebRequest.Result.Success ? DownloadHandlerAudioClip.GetContent(req) : null;
            if (clip == null)
            {
                error = "açılamadı: " + (string.IsNullOrEmpty(req.error) ? t.name : req.error);
                Changed?.Invoke();
                yield break;
            }
            if (source.clip != null) Destroy(source.clip);
            source.clip = clip;
            source.Play();
            playingFlag = true;
            pausedFlag = false;
            startedAt = Time.time;
            ResetBeat();
            Changed?.Invoke();
        }
    }

    private AudioType TypeOf(string path)
    {
        string e = Path.GetExtension(path).ToLowerInvariant();
        if (e == ".mp3") return AudioType.MPEG;
        if (e == ".wav") return AudioType.WAV;
        return e == ".ogg" ? AudioType.OGGVORBIS : AudioType.UNKNOWN;
    }

    // çalıyorsa duraklatır, duraklatılmışsa sürdürür, hiç başlamadıysa seçili parçayı çalar
    public void Toggle()
    {
        if (!playingFlag)
        {
            Play(index);
            return;
        }
        pausedFlag = !pausedFlag;
        if (pausedFlag) source.Pause();
        else source.UnPause();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (playingFlag && !pausedFlag) Toggle();
    }

    /// <summary>
    /// cümledeki kelimelerle parça adlarını eşler, yeterince tutan parçayı çalar (sadeleştirilmiş metin verilir); bulunamazsa false
    /// </summary>
    public bool PlayMatching(string folded)
    {
        HashSet<string> q = Words(folded);
        int best = -1;
        float bestScore = 0f;
        for (int i = 0; i < tracks.Count; i++)
        {
            HashSet<string> t = Words(DuckKnowledge.Fold(tracks[i].name));
            if (t.Count == 0) continue;
            float score = t.Count(tt => q.Any(qq => SameWord(qq, tt))) / (float)t.Count;
            if (score <= bestScore) continue;
            bestScore = score;
            best = i;
        }
        if (best < 0 || bestScore < titleMatch) return false;
        Play(best);
        return true;
    }

    // ek farklarını ön ek ilişkisiyle eşler (en az 4 harf), kısa kelimeler tam eşleşmeli
    private bool SameWord(string a, string b) => a == b || (Mathf.Min(a.Length, b.Length) >= 4 && (a.StartsWith(b, System.StringComparison.Ordinal) || b.StartsWith(a, System.StringComparison.Ordinal)));

    private HashSet<string> Words(string folded)
    {
        HashSet<string> set = new HashSet<string>();
        foreach (string w in System.Text.RegularExpressions.Regex.Split(folded, "[^a-z0-9]+")) if (w.Length >= minWordLength) set.Add(w);
        return set;
    }

    public void Stop()
    {
        if (loadRoutine != null) StopCoroutine(loadRoutine);
        loadingFlag = false;
        playingFlag = false;
        pausedFlag = false;
        source.Stop();
        Changed?.Invoke();
    }

    public void Next() => Play(NextIndex(true));

    public void Prev()
    {
        if (playingFlag && source.time > restartSec) source.time = 0f;
        else Play(index - 1);
    }

    // 0-1 arası konuma sarar
    public void Seek(float t01)
    {
        if (source.clip != null) source.time = Mathf.Min(Mathf.Clamp01(t01) * source.clip.length, source.clip.length - seekEndGuard);
    }

    /// <summary>
    /// parçayı Windows'un varsayılan uygulamasında açar; oyun içinde analiz edilemeyeceği için elle dans (metronom) açılır
    /// </summary>
    public void OpenExternal(int i)
    {
        if (i < 0 || i >= tracks.Count) return;
        Stop();
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(tracks[i].path) { UseShellExecute = true });
        SetManualDance(true);
    }

    public void SetManualDance(bool on)
    {
        manualFlag = on;
        if (on) Bpm = DuckSettings.Instance != null ? DuckSettings.Instance.Value.manualBpm : Bpm;
        Changed?.Invoke();
    }

    // sıradaki parça: karışıksa rastgele, değilse bir sonraki; liste sonunda sarar
    private int NextIndex(bool force)
    {
        DuckSettings.Data d = DuckSettings.Instance != null ? DuckSettings.Instance.Value : new DuckSettings.Data();
        if (!force && d.repeatMode == 2) return index;
        if (d.shuffleFlag && tracks.Count > 1)
        {
            int r = Random.Range(0, tracks.Count - 1);
            return r >= index ? r + 1 : r;
        }
        return index + 1;
    }

    ////////////////////// her kare

    private void Update()
    {
        bool analyzing = playingFlag && !pausedFlag && source.isPlaying;
        bool metronome = manualFlag && !analyzing;
        if (analyzing) Analyze();
        else DecayLevel();
        UpdateVolume();
        Pulse = Mathf.Max(0f, Pulse - pulseDecay * Time.deltaTime);
        if (analyzing || metronome) Phase += Time.deltaTime * Bpm / 60f;
        if (metronome) Metronome();
        CheckEnd();
        SyncDance(analyzing, metronome);
    }

    private void DecayLevel() => Level = Mathf.MoveTowards(Level, 0f, levelSmooth * Time.deltaTime);

    /// <summary>
    /// bas bantı enerjisi ortalamasını geçince vuruş sayar: nabız, faz toparlama ve tempo kestirimi
    /// </summary>
    private void Analyze()
    {
        source.GetSpectrumData(spectrum, 0, FFTWindow.BlackmanHarris);
        float energy = 0f;
        for (int i = 0; i < bassBins; i++) energy += spectrum[i];
        Level = Mathf.Lerp(Level, Mathf.Clamp01(energy * levelGain), 1f - Mathf.Exp(-levelSmooth * Time.deltaTime));
        bool onset = energy > bassAvg * onsetRatio && energy > onsetMinEnergy && Time.time - lastOnset > onsetMinGap;
        bassAvg = Mathf.Lerp(bassAvg, energy, 1f - Mathf.Exp(-avgSmooth * Time.deltaTime));
        if (onset) OnOnset();
    }

    private void OnOnset()
    {
        float now = Time.time;
        if (lastOnset > 0f) AddBpm(60f / (now - lastOnset));
        lastOnset = now;
        Pulse = 1f;
        Phase += (Mathf.Round(Phase) - Phase) * syncStrength;
    }

    // aralıktan çıkan tempo kabul aralığına katlanır, son birkaç değerin ortancası alınır
    private void AddBpm(float candidate)
    {
        while (candidate < bpmMin) candidate *= 2f;
        while (candidate > bpmMax) candidate /= 2f;
        bpmList.Add(candidate);
        if (bpmList.Count > bpmHistory) bpmList.RemoveAt(0);
        List<float> sorted = new List<float>(bpmList);
        sorted.Sort();
        Bpm = sorted[sorted.Count / 2];
    }

    // analiz yokken sabit tempo: her tam vuruşta nabız
    private void Metronome()
    {
        Level = Mathf.Lerp(Level, metronomeLevel, 1f - Mathf.Exp(-levelSmooth * Time.deltaTime));
        int beat = Mathf.FloorToInt(Phase);
        if (beat == lastBeat) return;
        lastBeat = beat;
        Pulse = 1f;
    }

    private void ResetBeat()
    {
        bassAvg = 0f;
        lastOnset = -1f;
        bpmList.Clear();
        Bpm = DuckSettings.Instance != null ? DuckSettings.Instance.Value.manualBpm : Bpm;
        Phase = 0f;
        lastBeat = 0;
    }

    // duck konuşurken müziği yumuşakça kısar
    private void UpdateVolume()
    {
        bool talking = DuckVoice.Instance != null && DuckVoice.Instance.Speaking;
        float goal = baseVolume * (talking ? duckingVolume : 1f);
        curVolume = Mathf.MoveTowards(curVolume, goal, duckingSpeed * Time.deltaTime);
        source.volume = curVolume;
    }

    private void CheckEnd()
    {
        if (!playingFlag || pausedFlag || loadingFlag || Time.time < startedAt + nextDelay || source.isPlaying) return;
        DuckSettings.Data d = DuckSettings.Instance != null ? DuckSettings.Instance.Value : new DuckSettings.Data();
        bool last = index >= tracks.Count - 1 && !d.shuffleFlag;
        if (d.repeatMode == 0 && last) Stop();
        else Play(NextIndex(false));
    }

    /// <summary>
    /// duck'a dans etme / bırakma bilgisini verir (ayarlarda dans kapalıysa yalnızca elle dans etkiler)
    /// </summary>
    private void SyncDance(bool analyzing, bool metronome)
    {
        bool danceOn = DuckSettings.Instance == null || DuckSettings.Instance.Value.danceFlag;
        bool want = metronome || (analyzing && danceOn);
        if (want == danceWanted || duck == null) return;
        danceWanted = want;
        duck.Dancing = want;
    }
}
