using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 튜토리얼이 아닌 비콘이 활성화될 때마다 활동 중인 Monster 1/2 에 강제 어그로(기본 10초)를 건다.
/// GameProgress.Changed 로 활성 비콘 수의 '증가'만 감지하므로 한 비콘당 한 번만 발동한다 (튜토리얼 비콘은 GameProgress 에 보고되지 않는다).
/// Monster 2 등장 컷씬(Monster2ReleaseSequence)이 진행 중이거나 곧 시작될 때는 보류했다가 끝난 뒤 적용한다.
/// 씬에 따로 배치할 필요 없이 자동 생성된다.
/// </summary>
public class BeaconForcedAggro : MonoBehaviour
{
    public const float Duration = 10f;

    static BeaconForcedAggro instance;
    int lastCount;
    bool pending;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("BeaconForcedAggro");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<BeaconForcedAggro>();
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    /// <summary>개발용 비콘 완료(F1~F5, Beacon.DebugComplete) 중에는 true: 그 활성화는 강제 어그로를 예약하지 않는다.</summary>
    public static bool IgnoreActivation { get; set; }
#endif

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        instance = null;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        IgnoreActivation = false;
#endif
    }

    void OnEnable()
    {
        GameProgress.Changed += OnProgress;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        GameProgress.Changed -= OnProgress;
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        // 재시작: 새 GameProgress 는 0 부터 다시 센다. GameProgress.Changed 는 씬 로드 때 초기화되지 않으므로 상태만 리셋.
        lastCount = 0;
        pending = false;
    }

    void OnProgress()
    {
        int count = GameProgress.ActiveBeacons;
        if (count <= lastCount) { lastCount = Mathf.Min(lastCount, count); return; }
        lastCount = count;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (IgnoreActivation) return;   // 개수만 따라가고 예약하지 않는다 (앞선 일반 활성화의 예약은 그대로)
#endif
        pending = true;
    }

    void Update()
    {
        if (!pending) return;
        if (PlayerCaughtSequence.IsRunning || GameProgress.IsEnded) { if (GameProgress.IsEnded) pending = false; return; }

        var release = FindFirstObjectByType<Monster2ReleaseSequence>(FindObjectsInactive.Include);
        bool releaseOwed = release != null && !Monster2ReleaseSequence.IsReleased && GameProgress.ActiveBeacons >= release.releaseAtBeaconCount;
        if (Monster2ReleaseSequence.IsPlaying || ExitCutsceneController.IsPlaying || releaseOwed) return;   // 컷씬 보류
        // 마지막 비콘: 탈출 컷씬은 한 프레임 뒤에 시작하므로 IsPlaying 만으로는 막히지 않는다 → 컷씬이 끝날 때까지 보류
        if (GameProgress.EscapeUnlocked && !ExitCutsceneController.Finished
            && FindFirstObjectByType<ExitCutsceneController>() != null) return;

        pending = false;
        foreach (var m in FindObjectsByType<MonsterChase>(FindObjectsSortMode.None)) m.ForceAggro(Duration);
        bool houndActive = release == null || Monster2ReleaseSequence.IsReleased;
        if (houndActive)
            foreach (var h in FindObjectsByType<MonsterHoundAI>(FindObjectsSortMode.None)) h.ForceAggro(Duration);
    }
}
