using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BscTable;
using UnityEngine;

/// <summary>Artwork placement on the game's existing portrait widgets.</summary>
[DefaultExecutionOrder(-150)]
internal sealed class LocalPortraitEditor : MonoBehaviour
{
    internal enum View { Frame, Collection, Detail, Attack, Skill, Viewer, Thumbnail, BattleCard }

    private const string LayoutFileName = "PortraitLayouts.json";

    private const float MinimumScale = .35f;
    private const float MaximumScale = 3f;
    private const float MaximumOffset = 1.25f;
    internal static LocalPortraitEditor Instance { get; private set; }
    internal static bool CapturesInput => Instance != null &&
        (Instance.open || Instance.mobile && (Instance.openerFinger >= 0 || Time.frameCount <= Instance.blockInputThrough));

    [Serializable]
    private sealed class Document
    {
        public int version = 1;
        public string clientVersion;
        public Placement[] portraits = Array.Empty<Placement>();
    }

    [Serializable]
    internal struct Placement
    {
        public int cardId, skinId;
        public View view;
        public float x, y, scale;

        internal (int Card, int Skin, View Context) Key => (cardId, skinId, view);
        internal bool IsDefault => x == 0f && y == 0f && scale == 1f;
    }

    private readonly Dictionary<UIWidget, (int Card, int Skin, View Context, string Name, bool AtlasHasOnePortrait)> widgets = new();
    private Dictionary<(int Card, int Skin, View Context), Placement> bundled = new();
    private Dictionary<(int Card, int Skin, View Context), Placement> saved = new();
    private readonly Dictionary<(int Card, int Skin, View Context), Placement> changes = new();
    private UIWidget selected;
    private (int Card, int Skin, View Context) selectedKey;
    private bool canEdit, open, dragging, mobile;
    private bool mobileEntryVisible;
    private int openerFinger = -1, dragFinger = -1, pinchFinger = -1, blockInputThrough = -1;
    private float pinchSpan;
    private Vector2 lastPointer;
    private string layoutPath;
    private string status;
    private Font font;
    private BscBattle.BattleStage frozenBattle;
    private float previousTimeScale;
    private UiActCard previewActor;
    private bool previewActive, previewEnabled;
    private float previewAlpha, battleCardAlpha;
    private Vector3 previewLocalPosition;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Initialize()
    {
        if (Application.platform != RuntimePlatform.WindowsPlayer && Application.platform != RuntimePlatform.WindowsEditor) return;
        bool edit = Environment.GetEnvironmentVariable("BNSM_PORTRAIT_EDITOR") == "1" ||
            Environment.GetCommandLineArgs().Contains("-bnsm-portrait-editor");
        string path = Environment.GetEnvironmentVariable("BNSM_PORTRAIT_LAYOUT_PATH");
        if (string.IsNullOrEmpty(path)) path = Path.Combine(Application.persistentDataPath, LayoutFileName);
        string baseline = Path.Combine(Application.streamingAssetsPath, LayoutFileName);
        if (!edit && !File.Exists(path) && !File.Exists(baseline)) return;
        Install(edit, false, path, baseline);
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    internal static string ReadAndroidContentSelection(string workspace)
    {
        using var bridge = new AndroidJavaClass("local.bnsm.bridge.LocalSupport");
        string[] settings = bridge.CallStatic<string[]>("gameContentSettings", workspace);
        if (settings[1] == "1" && Instance == null)
            Install(true, true, Path.Combine(Application.persistentDataPath, LayoutFileName), null);
        return settings[0];
    }
#endif

    private static void Install(bool edit, bool touch, string path, string baseline)
    {
        var editor = new GameObject("Portrait Layout Editor").AddComponent<LocalPortraitEditor>();
        DontDestroyOnLoad(editor.gameObject);
        Instance = editor;
        editor.canEdit = edit;
        editor.mobile = touch;
        editor.layoutPath = Path.GetFullPath(path);
        try { editor.bundled = ReadLayout(baseline); editor.saved = ReadLayout(editor.layoutPath); }
        catch (Exception error) { editor.status = "读取布局失败：" + error.Message; }
    }

    internal static void Bind(UIWidget widget, CardData card, int skin, View view)
    {
        if (Instance == null || widget == null || card == null) return;
        bool standaloneThumbnail = view == View.Thumbnail && LocalModPortraits.Find(card, skin) != null;
        Instance.widgets[widget] = (card.Id, skin, view, Instance.canEdit ? card.GetName() : null, standaloneThumbnail);
        widget.MarkAsChangedLite();
    }

    internal static void Clear(UIWidget widget)
    {
        if (Instance != null && widget != null && Instance.widgets.Remove(widget)) widget.MarkAsChangedLite();
    }

    internal static void SetView(UITexture widget, View view)
    {
        if (Instance == null || widget == null || !Instance.widgets.TryGetValue(widget, out var data) || data.Context == view) return;
        Instance.widgets[widget] = (data.Card, data.Skin, view, data.Name, data.AtlasHasOnePortrait);
        widget.MarkAsChangedLite();
    }

    private static Dictionary<(int Card, int Skin, View Context), Placement> ReadLayout(string path)
    {
        var entries = new Dictionary<(int, int, View), Placement>();
        if (!File.Exists(path)) return entries;
        if (new FileInfo(path).Length > 1024 * 1024) throw new InvalidDataException("布局文件超过 1 MB。");
        var document = JsonUtility.FromJson<Document>(File.ReadAllText(path));
        if (document == null || document.version != 1 || document.portraits == null || document.portraits.Length > 4096)
            throw new InvalidDataException("布局文件格式无效。");
        foreach (var placement in document.portraits)
        {
            if (placement.cardId <= 0 || placement.skinId < 0 || !Enum.IsDefined(typeof(View), placement.view) ||
                !(Mathf.Abs(placement.x) <= MaximumOffset && Mathf.Abs(placement.y) <= MaximumOffset &&
                    placement.scale >= MinimumScale && placement.scale <= MaximumScale) || !entries.TryAdd(placement.Key, placement))
                throw new InvalidDataException("布局文件中有无效或重复的立绘条目。");
        }
        return entries;
    }

    private Placement GetPlacement((int Card, int Skin, View Context) key)
    {
        if (changes.TryGetValue(key, out var placement) || saved.TryGetValue(key, out placement)) return placement;
        return DefaultPlacement(key);
    }

    private Placement DefaultPlacement((int Card, int Skin, View Context) key)
    {
        if (bundled.TryGetValue(key, out var placement)) return placement;
        return new Placement { cardId = key.Card, skinId = key.Skin, view = key.Context, scale = 1f };
    }

    private void SetPlacement(Placement placement)
    {
        placement.x = Mathf.Clamp(placement.x, -MaximumOffset, MaximumOffset);
        placement.y = Mathf.Clamp(placement.y, -MaximumOffset, MaximumOffset);
        placement.scale = Mathf.Clamp(placement.scale, MinimumScale, MaximumScale);
        if (placement.Equals(saved.TryGetValue(placement.Key, out var previous) ? previous : DefaultPlacement(placement.Key)))
            changes.Remove(placement.Key);
        else
            changes[placement.Key] = placement;
        foreach (var binding in widgets)
            if ((binding.Value.Card, binding.Value.Skin, binding.Value.Context) == placement.Key)
                binding.Key.MarkAsChangedLite();
        status = null;
    }

    internal bool Save()
    {
        if (changes.Count == 0) return true;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(layoutPath));
            using (File.Open(layoutPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var merged = ReadLayout(layoutPath);
                foreach (var adjustment in changes)
                    if (adjustment.Value.Equals(DefaultPlacement(adjustment.Key))) merged.Remove(adjustment.Key); else merged[adjustment.Key] = adjustment.Value;
                WriteLayout(layoutPath, merged.Values);
                saved = merged;
                changes.Clear();
            }
            RefreshWidgets();
            status = "布局已保存到本机。";
            return true;
        }
        catch (Exception error)
        {
            status = "保存失败：" + error.Message;
            return false;
        }
    }

    internal string Export()
    {
        try
        {
            var effective = new Dictionary<(int, int, View), Placement>(bundled);
            foreach (var entry in saved) effective[entry.Key] = entry.Value;
            foreach (var entry in changes) effective[entry.Key] = entry.Value;
            string directory = Path.Combine(Path.GetDirectoryName(layoutPath), "PortraitLayoutExports", DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, LayoutFileName);
            WriteLayout(path, effective.Values.Where(p => !p.IsDefault));
            GUIUtility.systemCopyBuffer = path;
            status = "已导出布局并复制文件路径。";
            return path;
        }
        catch (Exception error)
        {
            status = "导出失败：" + error.Message;
            return null;
        }
    }

    private static void WriteLayout(string path, IEnumerable<Placement> placements)
    {
        var entries = placements.OrderBy(p => p.cardId).ThenBy(p => p.skinId).ThenBy(p => p.view).ToArray();
        if (entries.Length > 4096) throw new IOException("布局数量超过 4096 条。");
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonUtility.ToJson(new Document { clientVersion = Application.version, portraits = entries }, true));
            if (File.Exists(path)) File.Replace(temporary, path, null); else File.Move(temporary, path);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void RefreshWidgets()
    {
        foreach (var widget in widgets.Keys) widget.MarkAsChangedLite();
    }

    private static Rect Resize(Rect source, Placement placement)
    {
        Vector2 center = source.center + Vector2.Scale(source.size, new Vector2(placement.x, placement.y));
        Vector2 size = source.size * placement.scale;
        return new Rect(center - size / 2f, size);
    }

    private static bool Intersect(Rect a, Rect b, out Rect result)
    {
        result = Rect.MinMaxRect(Mathf.Max(a.xMin, b.xMin), Mathf.Max(a.yMin, b.yMin),
            Mathf.Min(a.xMax, b.xMax), Mathf.Min(a.yMax, b.yMax));
        return result.width > 0f && result.height > 0f;
    }

    internal static Rect BoundsOf(UIWidget widget) => widget is UITexture texture ? texture.PortraitEditBounds : ((UISprite)widget).PortraitEditBounds;
    private static bool Rectangular(UIWidget widget) => widget is UITexture texture ? texture.PortraitEditIsRectangular : ((UISprite)widget).PortraitEditIsRectangular;
    private static bool HasMask(UIWidget widget) => widget is UITexture texture ? texture.PortraitEditHasMask : ((UISprite)widget).UseUV2;
    private static bool Clipped(View view) => view == View.Frame || view == View.BattleCard || view == View.Thumbnail;

    internal static void EditGeometry(UIWidget widget, BetterList<Vector3> vertices, BetterList<Vector2> uv,
        BetterList<Color32> colors, BetterList<Vector2> mask, int start)
    {
        if (Instance == null || !Instance.widgets.TryGetValue(widget, out var data)) return;
        var placement = Instance.GetPlacement((data.Card, data.Skin, data.Context));
        if (placement.IsDefault) return;
        Rect original = BoundsOf(widget);
        if (original.width <= .0001f || original.height <= .0001f) return;
        if (data.AtlasHasOnePortrait)
        {
            EditThumbnailCrop(widget, uv, mask, start, placement);
            return;
        }
        Rect adjusted = Resize(original, placement);

        if (!Clipped(data.Context) || !Rectangular(widget))
        {
            Vector2 translation = adjusted.center - original.center;
            for (int i = start; i < start + 4; i++)
                vertices.buffer[i] = (Vector3)(original.center + translation) + (vertices.buffer[i] - (Vector3)original.center) * placement.scale;
            return;
        }

        if (!Intersect(original, adjusted, out var clip))
        {
            vertices.size = uv.size = colors.size = mask.size = start;
            return;
        }

        Vector2 artMin = uv.buffer[start + 2], artMax = uv.buffer[start];
        Vector2 maskMin = mask.buffer[start + 2], maskMax = mask.buffer[start];
        Vector2 maskTopLeft = mask.buffer[start + 3], maskBottomRight = mask.buffer[start + 1];
        bool hasMask = HasMask(widget);
        for (int corner = 0; corner < 4; corner++)
        {
            float x = corner < 2 ? clip.xMax : clip.xMin;
            float y = corner == 0 || corner == 3 ? clip.yMax : clip.yMin;
            int index = start + corner;
            vertices.buffer[index] = new Vector3(x, y, 0f);
            uv.buffer[index] = Sample(artMin, artMax, adjusted, x, y);
            if (!hasMask) mask.buffer[index] = uv.buffer[index];
            else
            {
                Vector2 left = Vector2.Lerp(maskMin, maskTopLeft, Mathf.InverseLerp(original.yMin, original.yMax, y));
                Vector2 right = Vector2.Lerp(maskBottomRight, maskMax, Mathf.InverseLerp(original.yMin, original.yMax, y));
                mask.buffer[index] = Vector2.Lerp(left, right, Mathf.InverseLerp(original.xMin, original.xMax, x));
            }
        }
    }

    private static void EditThumbnailCrop(UIWidget widget, BetterList<Vector2> uv, BetterList<Vector2> mask, int start, Placement placement)
    {
        Vector2 low = uv.buffer[start + 2], high = uv.buffer[start];
        Vector2 sourceSize = high - low;
        if (sourceSize.x <= 0f || sourceSize.y <= 0f) return;
        // The mod thumbnail owns its entire texture, so the square can pan past the initial crop.
        Vector2 size = sourceSize / Mathf.Max(placement.scale, Mathf.Max(sourceSize.x, sourceSize.y));
        Vector2 center = (low + high) * .5f - Vector2.Scale(size, new Vector2(placement.x, placement.y));
        low = new Vector2(Mathf.Clamp(center.x - size.x * .5f, 0f, 1f - size.x),
            Mathf.Clamp(center.y - size.y * .5f, 0f, 1f - size.y));
        high = low + size;
        uv.buffer[start] = high;
        uv.buffer[start + 1] = new Vector2(high.x, low.y);
        uv.buffer[start + 2] = low;
        uv.buffer[start + 3] = new Vector2(low.x, high.y);
        if (!HasMask(widget)) for (int i = start; i < start + 4; i++) mask.buffer[i] = uv.buffer[i];
    }

    private static Vector2 Sample(Vector2 min, Vector2 max, Rect source, float x, float y) =>
        new Vector2(Mathf.Lerp(min.x, max.x, Mathf.InverseLerp(source.xMin, source.xMax, x)),
            Mathf.Lerp(min.y, max.y, Mathf.InverseLerp(source.yMin, source.yMax, y)));

    private void Update()
    {
        if (!canEdit) return;
        if (mobile)
        {
            mobileEntryVisible = !open && widgets.Keys.Any(IsVisible);
            if (openerFinger >= 0 || dragFinger >= 0 || (open || mobileEntryVisible) && Input.touchCount > 0)
                ProcessTouches(Input.touches);
        }
        else
        {
            if (Input.GetKeyDown(KeyCode.F8) && !Input.GetMouseButton(0)) SetOpen(!open);
            if (open && Input.GetKeyDown(KeyCode.S) &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))) Save();
        }
        if (open && previousTimeScale > 0f && (frozenBattle == null || !frozenBattle.isActiveAndEnabled)) ReleaseBattle();
    }

    internal static bool CloseOnBack()
    {
        if (Instance == null || !Instance.open) return false;
        Instance.SetOpen(false);
        return true;
    }

    private void OnApplicationPause(bool paused)
    {
        if (!paused || !mobile) return;
        openerFinger = -1;
        if (open) SetOpen(false);
    }

    internal void SetOpen(bool value)
    {
        open = value;
        dragging = false;
        dragFinger = pinchFinger = -1;
        if (mobile) blockInputThrough = Time.frameCount + 1;
        if (font == null && open)
            font = mobile ? LocalBranding.ChineseFont : Font.CreateDynamicFontFromOSFont(new[] { "Microsoft YaHei", "SimHei" }, 15);
        if (open && LocalMode.UsesLocalServer && Time.timeScale > 0f)
        {
            var battle = FindObjectOfType<BscBattle.BattleStage>();
            if (battle != null && battle.GetCurrentState() == BscBattle.BATTLE_STATE.ACT_BATTLE)
            {
                frozenBattle = battle;
                previousTimeScale = Time.timeScale;
                Time.timeScale = 0f;
            }
        }
        if (!open) ReleaseBattle();
    }

    private void ReleaseBattle()
    {
        RestoreBattlePortrait();
        if (previousTimeScale > 0f && Time.timeScale == 0f) Time.timeScale = previousTimeScale;
        frozenBattle = null;
        previousTimeScale = 0f;
    }

    private void OnDestroy() => ReleaseBattle();

    internal bool PreviewAttack(UiActCard actor)
    {
        if (frozenBattle == null || actor == null || actor.cardImageFull == null || actor.cardImage == null ||
            !widgets.ContainsKey(actor.cardImageFull)) return false;
        RestoreBattlePortrait();
        previewActor = actor;
        previewActive = actor.cardImageFull.gameObject.activeSelf;
        previewEnabled = actor.cardImageFull.enabled;
        previewAlpha = actor.cardImageFull.alpha;
        battleCardAlpha = actor.cardImage.alpha;
        previewLocalPosition = actor.cardImageFull.transform.localPosition;
        actor.cardImageFull.gameObject.SetActive(true);
        actor.cardImageFull.enabled = true;
        actor.cardImageFull.alpha = 1f;
        actor.cardImage.alpha = 0f;
        // In a normal battle the attack animation lifts this texture above the card.
        var camera = NGUITools.FindCameraForLayer(actor.cardImageFull.gameObject.layer);
        if (camera != null)
        {
            Vector3 position = camera.WorldToScreenPoint(actor.cardImageFull.transform.position);
            float cardDepth = camera.WorldToScreenPoint(actor.cardImage.transform.position).z;
            position.z = Mathf.Max(camera.nearClipPlane + .01f, Mathf.Min(position.z, cardDepth) - .15f);
            actor.cardImageFull.transform.position = camera.ScreenToWorldPoint(position);
        }
        SelectWidget(actor.cardImageFull);
        return true;
    }

    private void RestoreBattlePortrait()
    {
        if (previewActor == null) return;
        if (previewActor.cardImageFull != null)
        {
            previewActor.cardImageFull.transform.localPosition = previewLocalPosition;
            previewActor.cardImageFull.alpha = previewAlpha;
            previewActor.cardImageFull.enabled = previewEnabled;
            previewActor.cardImageFull.gameObject.SetActive(previewActive);
        }
        if (previewActor.cardImage != null) previewActor.cardImage.alpha = battleCardAlpha;
        previewActor = null;
    }

    private static Vector2 PivotOf(UIWidget widget) => Vector2.Scale(widget.pivotOffset, widget.relativeSize);

    private static bool TryPoint(UIWidget widget, Vector2 screen, out Vector2 local)
    {
        var camera = NGUITools.FindCameraForLayer(widget.gameObject.layer);
        local = default;
        if (camera == null) return false;
        Ray ray = camera.ScreenPointToRay(new Vector2(screen.x, Screen.height - screen.y));
        var plane = new Plane(widget.transform.forward, widget.transform.position);
        if (!plane.Raycast(ray, out float distance)) return false;
        local = (Vector2)widget.transform.InverseTransformPoint(ray.GetPoint(distance)) - PivotOf(widget);
        return true;
    }

    private static bool IsVisible(UIWidget widget) => widget != null && widget.isActiveAndEnabled && widget.isVisible && widget.mainTexture != null;

    private bool SelectionIsCurrent() => IsVisible(selected) && widgets.TryGetValue(selected, out var data) &&
        (data.Card, data.Skin, data.Context) == selectedKey;

    private bool SelectAt(Vector2 pointer)
    {
        var attack = previewActor == null ? null : previewActor.cardImageFull;
        if (attack != null && widgets.TryGetValue(attack, out var preview) && TryPoint(attack, pointer, out var attackPoint) &&
            TryVisibleBounds(attack, preview, out Rect previewBounds) && previewBounds.Contains(attackPoint))
        {
            SelectWidget(attack);
            return true;
        }
        UIWidget best = null;
        float nearest = float.PositiveInfinity;
        foreach (var binding in widgets)
        {
            var widget = binding.Key;
            var data = binding.Value;
            if (!IsVisible(widget) || !TryPoint(widget, pointer, out var local)) continue;
            if (!TryVisibleBounds(widget, data, out Rect moved)) continue;
            if (!moved.Contains(local)) continue;
            var camera = NGUITools.FindCameraForLayer(widget.gameObject.layer);
            float depth = camera.WorldToScreenPoint(widget.transform.position).z - camera.depth * 10000f - widget.depth * .0001f;
            if (depth >= nearest) continue;
            best = widget;
            nearest = depth;
        }
        if (best == null) return false;
        if (previewActor != null && !best.transform.IsChildOf(previewActor.transform)) RestoreBattlePortrait();
        SelectWidget(best);
        return true;
    }

    private void SelectWidget(UIWidget widget)
    {
        selected = widget;
        var key = widgets[widget];
        selectedKey = (key.Card, key.Skin, key.Context);
    }

    internal bool Pointer(EventType input, Vector2 position, float wheel = 0f)
    {
        if (!open) return false;
        if (input == EventType.MouseDown)
        {
            dragging = SelectAt(position);
            lastPointer = position;
            return dragging;
        }
        if (input == EventType.MouseUp)
        {
            bool wasDragging = dragging;
            dragging = false;
            return wasDragging;
        }
        if (input == EventType.ScrollWheel && !SelectionIsCurrent() && !SelectAt(position)) return false;
        if (!SelectionIsCurrent() || !TryPoint(selected, position, out var point)) return false;

        var bounds = BoundsOf(selected);
        if (bounds.width <= .0001f || bounds.height <= .0001f) return false;
        var placement = GetPlacement(selectedKey);
        if (input == EventType.MouseDrag && dragging && TryPoint(selected, lastPointer, out var previous))
        {
            placement.x += (point.x - previous.x) / bounds.width;
            placement.y += (point.y - previous.y) / bounds.height;
            lastPointer = position;
        }
        else if (input == EventType.ScrollWheel)
        {
            Zoom(ref placement, bounds, point, Mathf.Pow(1.12f, Mathf.Clamp(wheel, -4f, 4f)));
        }
        else return false;
        SetPlacement(placement);
        return true;
    }

    private static void Zoom(ref Placement placement, Rect bounds, Vector2 point, float multiplier)
    {
        float scale = Mathf.Clamp(placement.scale * multiplier, MinimumScale, MaximumScale);
        Vector2 anchor = bounds.Contains(point) ? new Vector2((point.x - bounds.center.x) / bounds.width,
            (point.y - bounds.center.y) / bounds.height) : new Vector2(placement.x, placement.y);
        placement.x = anchor.x + (placement.x - anchor.x) * scale / placement.scale;
        placement.y = anchor.y + (placement.y - anchor.y) * scale / placement.scale;
        placement.scale = scale;
    }

    private static float MobileGuiScale => Mathf.Clamp(Screen.safeArea.height / 450f, .7f, 3f);
    private static Rect MobilePanel
    {
        get
        {
            Rect safe = Screen.safeArea;
            float unit = MobileGuiScale;
            return new Rect(safe.xMax / unit - 340f, (Screen.height - safe.yMax) / unit + 8f, 332f, 258f);
        }
    }
    private static Rect MobileEntry => new Rect(MobilePanel.xMax - 112f, MobilePanel.y + 76f, 112f, 44f);
    private static Vector2 GuiTouch(Touch touch) => new Vector2(touch.position.x, Screen.height - touch.position.y);
    private static bool Alive(Touch touch) => touch.phase != TouchPhase.Ended && touch.phase != TouchPhase.Canceled;
    private static bool OffPanel(Touch touch) => !MobilePanel.Contains(GuiTouch(touch) / MobileGuiScale);

    private void ProcessEntryTouches(Touch[] touches)
    {
        if (openerFinger >= 0)
        {
            foreach (Touch touch in touches)
            {
                if (touch.fingerId != openerFinger) continue;
                if (Alive(touch)) return;
                if (touch.phase == TouchPhase.Ended && MobileEntry.Contains(GuiTouch(touch) / MobileGuiScale)) SetOpen(true);
                break;
            }
            openerFinger = -1;
            blockInputThrough = Time.frameCount + 1;
            return;
        }
        if (!mobileEntryVisible) return;
        foreach (Touch touch in touches)
            if (touch.phase == TouchPhase.Began && MobileEntry.Contains(GuiTouch(touch) / MobileGuiScale))
            {
                openerFinger = touch.fingerId;
                break;
            }
    }

    internal void ProcessTouches(Touch[] touches)
    {
        if (!open)
        {
            ProcessEntryTouches(touches);
            return;
        }

        Touch? first = null, second = null;
        foreach (Touch touch in touches)
        {
            if (!Alive(touch)) continue;
            if (touch.fingerId == dragFinger) first = touch;
            if (touch.fingerId == pinchFinger) second = touch;
        }
        if (!first.HasValue)
        {
            Pointer(EventType.MouseUp, default);
            dragFinger = pinchFinger = -1;
            if (second is Touch remaining && SelectionIsCurrent())
            {
                dragFinger = remaining.fingerId;
                lastPointer = GuiTouch(remaining);
                dragging = true;
                return;
            }
            foreach (Touch touch in touches)
                if (touch.phase == TouchPhase.Began && OffPanel(touch) && Pointer(EventType.MouseDown, GuiTouch(touch)))
                {
                    dragFinger = touch.fingerId;
                    first = touch;
                    break;
                }
            if (!first.HasValue) return;
        }

        Vector2 position = GuiTouch(first.Value);
        if (!second.HasValue)
        {
            if (pinchFinger >= 0) lastPointer = position;
            pinchFinger = -1;
            foreach (Touch touch in touches)
                if (touch.fingerId != dragFinger && touch.phase == TouchPhase.Began && OffPanel(touch))
                {
                    pinchFinger = touch.fingerId;
                    pinchSpan = Vector2.Distance(position, GuiTouch(touch));
                    return;
                }
            if (first.Value.phase == TouchPhase.Moved) Pointer(EventType.MouseDrag, position);
            return;
        }

        Vector2 other = GuiTouch(second.Value);
        float span = Vector2.Distance(position, other);
        if (span > 1f && pinchSpan > 1f && !Mathf.Approximately(span, pinchSpan) && SelectionIsCurrent() &&
            TryPoint(selected, (position + other) * .5f, out Vector2 point))
        {
            Rect bounds = BoundsOf(selected);
            if (bounds.width > .0001f && bounds.height > .0001f)
            {
                var placement = GetPlacement(selectedKey);
                Zoom(ref placement, bounds, point, span / pinchSpan);
                SetPlacement(placement);
            }
        }
        pinchSpan = span;
        lastPointer = position;
    }

    private static string ViewName(View view) => view switch
    {
        View.Frame => "卡框内立绘",
        View.Collection => "收藏页选中卡",
        View.Detail => "卡牌／皮肤详情",
        View.Attack => "战斗出招立绘",
        View.Skill => "必杀展示",
        View.Thumbnail => "方形缩略图",
        View.BattleCard => "战斗阵位卡",
        _ => "立绘查看器"
    };

    private void OnGUI()
    {
        if (mobile)
        {
            if (!open && !mobileEntryVisible) return;
            GUI.depth = -21000;
            if (open && SelectionIsCurrent()) DrawOutline();
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(MobileGuiScale, MobileGuiScale, 1f));
            try
            {
                if (open) DrawControls(MobilePanel);
                else
                {
                    if (font == null) font = LocalBranding.ChineseFont;
                    GUI.Box(MobileEntry, "立绘调整", new GUIStyle(GUI.skin.button) { font = font, fontSize = 17 });
                }
            }
            finally { GUI.matrix = previous; }
            return;
        }
        if (!open) return;
        GUI.depth = -21000;
        var panel = new Rect(Screen.width - 348f, 40f, 332f, 244f);
        var input = Event.current;
        if ((dragging || !panel.Contains(input.mousePosition)) &&
            (input.type == EventType.ScrollWheel || input.button == 0) &&
            Pointer(input.type, input.mousePosition, -input.delta.y / 3f)) input.Use();
        if (SelectionIsCurrent()) DrawOutline();
        DrawControls(panel);
    }

    private void DrawControls(Rect panel)
    {
        var label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 15 };
        var button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 14 };
        var title = new GUIStyle(label) { fontSize = 18, fontStyle = FontStyle.Bold };
        bool selectedNow = SelectionIsCurrent();
        var buttonHeight = GUILayout.Height(mobile ? 36f : 24f);
        GUI.color = new Color(.07f, .11f, .15f, .97f);
        GUI.DrawTexture(panel, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUILayout.BeginArea(new Rect(panel.x + 13, panel.y + 8, panel.width - 26, panel.height - 16));
        GUILayout.BeginHorizontal();
        GUILayout.Label("立绘调整", title);
        if (GUILayout.Button(mobile ? "关闭" : "关闭 F8", button, GUILayout.Width(80), buttonHeight)) SetOpen(false);
        GUILayout.EndHorizontal();
        GUILayout.Label(mobile ? "点选立绘 · 单指拖动 · 双指缩放" : "点击立绘选中 · 左键拖动 · 滚轮缩放", label);
        GUILayout.Space(6);
        if (selectedNow)
        {
            var data = widgets[selected];
            var placement = GetPlacement(selectedKey);
            GUILayout.Label(ViewName(data.Context) + "  |  " + data.Name, label);
            GUILayout.Label($"缩放 {placement.scale:P0}    横向 {placement.x:+0.00;-0.00;0}    纵向 {placement.y:+0.00;-0.00;0}", label);
        }
        else GUILayout.Label("在当前界面点击要调整的立绘。", label);
        if (frozenBattle != null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("战斗已定格", label);
            if (previewActor != null)
            {
                if (GUILayout.Button("返回阵位卡", button, buttonHeight))
                {
                    var card = previewActor.cardImage;
                    RestoreBattlePortrait();
                    if (card != null && widgets.ContainsKey(card)) SelectWidget(card);
                }
            }
            else if (selectedNow && selectedKey.Context == View.BattleCard && GUILayout.Button("预览出招", button, buttonHeight))
                PreviewAttack(selected.GetComponentInParent<UiActCard>());
            GUILayout.EndHorizontal();
        }
        GUILayout.FlexibleSpace();
        GUILayout.BeginHorizontal();
        GUI.enabled = selectedNow;
        if (GUILayout.Button("还原当前", button, buttonHeight)) SetPlacement(DefaultPlacement(selectedKey));
        GUI.enabled = changes.Count != 0;
        if (GUILayout.Button("撤销未保存", button, buttonHeight)) { changes.Clear(); RefreshWidgets(); status = "已撤销未保存的调整。"; }
        if (GUILayout.Button(mobile ? "保存" : "保存 Ctrl+S", button, buttonHeight)) Save();
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label(status ?? (changes.Count == 0 ? (mobile ? "布局保存在本机。" : "按 F8 返回游戏操作。") : $"{changes.Count} 处未保存"), label);
        if (!mobile && GUILayout.Button("导出布局", button, GUILayout.Width(90))) Export();
        GUILayout.EndHorizontal();
        GUILayout.EndArea();
    }

    private void DrawOutline()
    {
        var camera = NGUITools.FindCameraForLayer(selected.gameObject.layer);
        if (camera == null) return;
        if (!TryVisibleBounds(selected, widgets[selected], out Rect moved)) return;
        Vector2 offset = PivotOf(selected);
        Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity), max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (int i = 0; i < 4; i++)
        {
            var local = new Vector2(i < 2 ? moved.xMin : moved.xMax, (i & 1) == 0 ? moved.yMin : moved.yMax);
            Vector3 screen = camera.WorldToScreenPoint(selected.transform.TransformPoint(local + offset));
            var point = new Vector2(screen.x, Screen.height - screen.y);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
        GUI.color = new Color(.32f, .92f, .97f, .95f);
        GUI.DrawTexture(new Rect(min.x, min.y, max.x - min.x, 1), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(min.x, max.y, max.x - min.x, 1), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(min.x, min.y, 1, max.y - min.y), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(max.x, min.y, 1, max.y - min.y), Texture2D.whiteTexture);
        GUI.color = Color.white;
    }

    private bool TryVisibleBounds(UIWidget widget, (int Card, int Skin, View Context, string Name, bool AtlasHasOnePortrait) data, out Rect bounds)
    {
        Rect original = BoundsOf(widget);
        bounds = data.AtlasHasOnePortrait ? original : Resize(original, GetPlacement((data.Card, data.Skin, data.Context)));
        return data.AtlasHasOnePortrait || !Clipped(data.Context) || !Rectangular(widget) || Intersect(original, bounds, out bounds);
    }
}
