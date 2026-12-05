using UnityEngine;

/// <summary>One passive, viewport-anchored credit across startup, loading and local gameplay.</summary>
public sealed class LocalBranding : MonoBehaviour
{
    public const string Maintainer = "QingMo";
    public const string RevivalCredit = "QingMo复活";
    public const string Community = "QQ群:1135026866";
    public const string ReleaseVersion = "1.106.0";
    public const string Credit = "移植与维护：QingMo";
    internal const string StartupDisclaimer = "本项目为玩家制作的非官方本地版，原作及相关素材版权归各自权利人所有。";
    internal const string FreeResourceNotice = "本项目资源免费获取。若通过付费购买获得，请联系卖家申请退款。";
    private GUIContent watermarkContent;
    private static Font chineseFont;
    internal static Font ChineseFont => chineseFont != null ? chineseFont :
        chineseFont = Resources.Load<Font>("fonts/ttf/zh-cn/Default");
    public static string DebugDescription { get; private set; } = "正在准备客户端诊断信息";
    private static LocalBranding instance;
    private GUIStyle style;

    private void Awake()
    {
        string platform;
        switch (Application.platform)
        {
            case RuntimePlatform.Android: platform = "Android"; break;
            case RuntimePlatform.IPhonePlayer: platform = "iOS"; break;
            case RuntimePlatform.WindowsPlayer:
            case RuntimePlatform.WindowsEditor: platform = "Windows"; break;
            default: platform = Application.platform.ToString(); break;
        }
        watermarkContent = new GUIContent(platform + "  v" + Application.version + "  ·  " + Community);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        if (!LocalMode.Enabled || instance != null) return;
        var owner = new GameObject("BnsmLocalBranding");
        DontDestroyOnLoad(owner);
        instance = owner.AddComponent<LocalBranding>();
    }

    public static void SetDiagnostics(string network, string originalBuild, string version, string fps)
    {
        DebugDescription = "客户端：" + version + "\n原版构建：" + (originalBuild ?? "").Trim() +
            "\n累计通信：" + network + (string.IsNullOrEmpty(fps) ? "" : "\n" + fps);
    }

    internal static void ApplyLoginCredit(ConnectDialog dialog)
    {
        if (!LocalMode.Enabled || dialog == null || dialog.serverName == null) return;
        UILabel title = dialog.serverName;
        Transform parent = title.transform.parent;
        Transform existing = parent.Find("Label_QingMoRevival");
        if (existing != null) return;

        // Share the original server-selector transform, so fitting, safe areas and
        // opening/closing follow the native login composition on all three clients.
        var owner = new GameObject("Label_QingMoRevival");
        owner.layer = title.gameObject.layer;
        owner.transform.SetParent(parent, false);
        Vector3 at = title.transform.localPosition;
        title.transform.localPosition = new Vector3(at.x, at.y + 11f, at.z);
        owner.transform.localPosition = new Vector3(at.x, at.y - 21f, at.z - 1f);
        owner.transform.localScale = new Vector3(18f, 18f, 1f);
        LocalUiLayoutRule.Set(owner, LocalUiLayoutRole.Content);
        UILabel label = owner.AddComponent<UILabel>();
        label.font = title.font;
        label.pivot = UIWidget.Pivot.Left;
        label.depth = title.depth + 1;
        label.text = RevivalCredit;
        label.color = new Color(.60f, .12f, .12f, 1f);
        label.effectStyle = UILabel.Effect.Shadow;
        label.effectColor = new Color(1f, 1f, 1f, .85f);
        label.effectDistance = Vector2.one;
        // No collider or event handler: the original selector keeps its input.
    }

    private void OnGUI()
    {
        // Labels only paint; they never consume pointer/touch events or create an input blocker.
        if (Event.current.type != EventType.Repaint) return;
        Matrix4x4 previousMatrix = GUI.matrix;
        int previousDepth = GUI.depth;
        GUI.matrix = Matrix4x4.identity;
        GUI.depth = 10000;
        try
        {
            if (style == null) style = new GUIStyle(GUI.skin.label) { font = ChineseFont };
            float scale = Mathf.Clamp(Screen.height / 720f, 1f, 2f);
            style.fontSize = Mathf.RoundToInt(14f * scale);
            style.fontStyle = FontStyle.Normal;
            style.alignment = TextAnchor.LowerRight;
            style.wordWrap = false;
            Rect safe = Screen.safeArea;
            if (safe.width <= 0 || safe.height <= 0) safe = new Rect(0, 0, Screen.width, Screen.height);
            float inset = 8f * scale;
            Vector2 size = style.CalcSize(watermarkContent);
            float available = Mathf.Max(1, safe.width - 2 * inset);
            if (size.x > available)
            {
                style.fontSize = Mathf.Max(8, Mathf.FloorToInt(style.fontSize * available / size.x));
                size = style.CalcSize(watermarkContent);
            }
            Rect bounds = new Rect(safe.xMax - size.x - inset,
                Screen.height - safe.yMin - size.y - (inset + 10 * scale), size.x, size.y);
            style.normal.textColor = new Color(0f, 0f, 0f, .68f);
            GUI.Label(new Rect(bounds.x + 1, bounds.y + 1, bounds.width, bounds.height), watermarkContent, style);
            style.normal.textColor = new Color(.78f, .81f, .83f, .8f);
            GUI.Label(bounds, watermarkContent, style);
        }
        finally { GUI.matrix = previousMatrix; GUI.depth = previousDepth; }
    }
}
