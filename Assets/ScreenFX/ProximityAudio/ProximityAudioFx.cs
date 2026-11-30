using System.Collections.Generic;
using DeadSignal.Audio;
using UnityEngine;

/// <summary>
/// ⑤ 근접 사운드 효과: 가장 가까운 괴물(MonsterChase / MonsterHoundAI)과의 거리에 따라
/// 주변 소리(기본 World / Ambience / BGM 그룹)를 로우패스로 먹먹하게 한다. 괴물(Enemy) 소리는 또렷하게 남는다.
/// - 씬에 붙일 필요 없음. 플레이 시작 시 스스로 생성된다 (씬 수정 X).
/// - 믹서 에셋을 수정하지 않는다. AudioManager 가 재생 중인 각 소리(AudioSource)에 AudioLowPassFilter 를 붙여 조절한다.
/// - AudioListener 의 은신용 로우패스(AmbienceSounds)는 건드리지 않는다. 둘 다 걸리면 겹쳐서 더 먹먹해진다.
/// - 잡힘 연출 / 컷씬 / 결말 / 타이틀 중에는 꺼진다.
/// - 이 폴더(Assets/ScreenFX/ProximityAudio)만으로 동작하며 다른 화면 효과에 의존하지 않는다.
/// </summary>
public class ProximityAudioFx : MonoBehaviour
{
    static ProximityAudioFx instance;

    public ProximityAudioFxSettings settings;

    const float RescanInterval = 2f;

    readonly List<MonsterChase> chasers = new List<MonsterChase>();
    readonly List<MonsterHoundAI> hounds = new List<MonsterHoundAI>();
    float nextScan;
    Transform player;

    // 필터를 붙인 소리 → 필터. 재사용되는 Voice 에 남아 있으므로 매 프레임 켜고 끈다.
    readonly Dictionary<AudioSource, AudioLowPassFilter> filters = new Dictionary<AudioSource, AudioLowPassFilter>();
    readonly HashSet<AudioSource> muffledNow = new HashSet<AudioSource>();
    readonly List<AudioSource> dead = new List<AudioSource>();

    float nearest = float.PositiveInfinity;
    float target;
    float current;
    float cutoff = 22000f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (instance != null) return;
        var go = new GameObject("[ScreenFX] ProximityAudio");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<ProximityAudioFx>();
    }

    void Awake()
    {
        if (settings == null) settings = ProximityAudioFxSettings.Load();
    }

    void OnDisable()
    {
        foreach (var f in filters.Values) if (f != null) f.enabled = false;
    }

    void OnDestroy()
    {
        foreach (var f in filters.Values) if (f != null) Destroy(f);
        filters.Clear();
        if (instance == this) instance = null;
    }

    void Update()
    {
        var s = settings;
        if (s == null) return;

        if (Time.unscaledTime >= nextScan) { nextScan = Time.unscaledTime + RescanInterval; Rescan(); }

        nearest = FindNearest();
        float t = s.startDistance > s.maxDistance
            ? Mathf.InverseLerp(s.startDistance, s.maxDistance, nearest)
            : (nearest <= s.maxDistance ? 1f : 0f);
        target = Mathf.Clamp01(s.response.Evaluate(t));

        bool on = s.effectEnabled && !Suppressed();
        current = Mathf.MoveTowards(current, on ? target : 0f, s.followSpeed * Time.unscaledDeltaTime);

        // 로그 스케일 보간이어야 귀에 고르게 들린다
        float open = Mathf.Max(10f, s.openCutoff), muffled = Mathf.Clamp(s.muffledCutoff, 10f, open);
        cutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(open), Mathf.Log(muffled), current));
    }

    // AudioManager(LateUpdate, 실행 순서 -1000) 가 소리를 정리한 뒤 적용
    void LateUpdate()
    {
        if (settings == null) return;
        bool active = current > 0.0001f;

        muffledNow.Clear();
        if (active)
        {
            foreach (var v in AudioManager.ActiveVoices)
            {
                var src = v.Source;
                if (src == null || !IsMuffledGroup(src)) continue;
                muffledNow.Add(src);
                if (!filters.ContainsKey(src)) filters[src] = GetOrAddFilter(src);
            }
        }

        dead.Clear();
        foreach (var kv in filters)
        {
            if (kv.Key == null || kv.Value == null) { dead.Add(kv.Key); continue; }
            bool muffle = muffledNow.Contains(kv.Key);
            kv.Value.enabled = muffle;
            if (muffle) kv.Value.cutoffFrequency = cutoff;
        }
        foreach (var k in dead) filters.Remove(k);
    }

    static AudioLowPassFilter GetOrAddFilter(AudioSource src)
    {
        var f = src.GetComponent<AudioLowPassFilter>();
        if (f == null) f = src.gameObject.AddComponent<AudioLowPassFilter>();
        f.cutoffFrequency = 22000f;
        return f;
    }

    bool IsMuffledGroup(AudioSource src)
    {
        var g = src.outputAudioMixerGroup;
        if (g == null) return false;
        var names = settings.muffledGroups;
        if (names == null) return false;
        for (int i = 0; i < names.Length; i++)
            if (string.Equals(names[i], g.name, System.StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    static bool Suppressed() =>
        PlayerCaughtSequence.IsRunning || ExitCutsceneController.IsPlaying || Monster2ReleaseSequence.IsPlaying
        || GameProgress.IsEnded || GameMenuManager.InTitle;

    void Rescan()
    {
        if (player == null)
        {
            var fpc = FindFirstObjectByType<FirstPersonController>();
            if (fpc != null) player = fpc.playerCamera != null ? fpc.playerCamera.transform : fpc.transform;
        }
        foreach (var c in FindObjectsByType<MonsterChase>(FindObjectsSortMode.None))
            if (!chasers.Contains(c)) chasers.Add(c);
        foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None))
            if (!hounds.Contains(h)) hounds.Add(h);
    }

    float FindNearest()
    {
        if (player == null) return float.PositiveInfinity;
        Vector3 p = player.position;
        float best = float.PositiveInfinity;
        for (int i = chasers.Count - 1; i >= 0; i--)
        {
            var c = chasers[i];
            if (c == null) { chasers.RemoveAt(i); continue; }
            if (!c.isActiveAndEnabled) continue;
            best = Mathf.Min(best, Vector3.Distance(p, c.transform.position));
        }
        for (int i = hounds.Count - 1; i >= 0; i--)
        {
            var h = hounds[i];
            if (h == null) { hounds.RemoveAt(i); continue; }
            if (!h.isActiveAndEnabled) continue;
            best = Mathf.Min(best, Vector3.Distance(p, h.transform.position));
        }
        return best;
    }

    void OnGUI()
    {
        if (settings == null || !settings.showDebug) return;
        string d = float.IsInfinity(nearest) ? "-" : nearest.ToString("0.0") + "m";
        GUI.Label(new Rect(10, 70, 500, 22),
            $"[ProximityAudio] 최근접 {d}  세기 {current:0.00}  cutoff {cutoff:0}Hz  필터 {muffledNow.Count}/{filters.Count}");
    }
}
