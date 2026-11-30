using UnityEngine;

public class EmergencyLight : MonoBehaviour
{
    [Header("연결")]
    public Beacon targetBeacon;
    public Transform roomLightsRoot;
    public Light ledLight;
    public Renderer ledRenderer;

    [Header("색")]
    public Color lockedColor = Color.red;
    public Color activeColor = Color.green;

    void OnEnable()
    {
        Beacon.AnyActivated += HandleBeaconActivated;
    }

    void OnDisable()
    {
        Beacon.AnyActivated -= HandleBeaconActivated;
    }

    void Start()
    {

    }

    void HandleBeaconActivated(Beacon beacon)
    {

    }
}
