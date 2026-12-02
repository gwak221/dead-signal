#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// 시네마틱 촬영용 단축키 (Editor / Development Build 전용). 메뉴/컷씬/엔딩 중에도 동작하며 화면 알림이 없다.
///   F9   게임 UI 숨김/복구. Canvas 의 enabled / 오브젝트는 건드리지 않고 출력 디스플레이만 바꾸므로,
///        컷씬이 숨긴 HUD 는 복구해도 숨김 상태 그대로이고 게임 시스템도 계속 돈다. 씬을 다시 불러오면 해제.
///   F10  전체 음소거/복구 (MasterAudio). 씬을 다시 불러와도 유지.
/// </summary>
[DefaultExecutionOrder(10000)] // 그 프레임에 새로 만들어진 UI 까지 처리
public class DevCapture : MonoBehaviour
{
    const int HiddenDisplay = 7;   // 사용하지 않는 디스플레이

    // 화면 연출(암전/피격/심박 터널/아이템 효과)과 엔딩 화면은 숨기지 않는다
    static readonly HashSet<string> Cinematic = new HashSet<string>
    {
        "ExitCutsceneFade", "Monster2ReleaseFade", "DeathCutoutCanvas",
        "PlayerBloodVignetteCanvas", "PlayerBloodDetailCanvas", "PlayerBloodOverBleedCanvas",
        "TunnelVisionCanvas", "ItemUseScreenEffect"
    };

    static DevCapture instance;
    readonly Dictionary<Canvas, int> hidden = new Dictionary<Canvas, int>();   // 원래 targetDisplay

    public static DevCapture Instance => instance;
    public bool UiHidden { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (instance != null) return;
        var go = new GameObject("DevCapture");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<DevCapture>();
    }

    void OnEnable() => SceneManager.sceneLoaded += OnSceneLoaded;

    void OnDisable()   // 종료 / Play Mode 이탈: 원상 복구
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SetUiHidden(false);
        MasterAudio.SetMuted(false);
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m) => SetUiHidden(false);

    void Update()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.f9Key.wasPressedThisFrame) SetUiHidden(!UiHidden);
        if (kb.f10Key.wasPressedThisFrame)
        {
            MasterAudio.SetMuted(!MasterAudio.Muted);
            Debug.Log("[Dev] AUDIO " + (MasterAudio.Muted ? "MUTED" : "RESTORED"));
        }
    }

    void LateUpdate()
    {
        if (UiHidden) Apply();
    }

    public void SetUiHidden(bool hide)
    {
        if (hide == UiHidden) return;
        UiHidden = hide;
        if (hide) Apply();
        else
        {
            foreach (var pair in hidden)
                if (pair.Key != null) pair.Key.targetDisplay = pair.Value;
            hidden.Clear();
        }
        Debug.Log("[Dev] UI " + (hide ? "HIDDEN" : "VISIBLE"));
    }

    void Apply()
    {
        foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!c.isRootCanvas || c.renderMode == RenderMode.WorldSpace) continue;
            if (c == GameProgress.EndingCanvas || Cinematic.Contains(c.name)) continue;
            if (c.name == "MenuCanvas" && GameMenuManager.MenuOpen)   // 타이틀/일시정지 메뉴는 조작할 수 있어야 한다
            {
                if (hidden.TryGetValue(c, out int original)) { c.targetDisplay = original; hidden.Remove(c); }
                continue;
            }
            if (hidden.ContainsKey(c)) continue;
            hidden.Add(c, c.targetDisplay);
            c.targetDisplay = HiddenDisplay;
        }
    }
}
#endif
