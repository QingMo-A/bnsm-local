using System;
using System.Collections.Generic;
using System.Linq;
using BscTable;
using DTO;
using UnityEngine;

// The story catalog supplies chapter order and progression. This view owns
// only presentation, navigation and the position of the chapter camera.
internal sealed partial class LocalStoryMap : Dialog
{
    private const float DrawerWidth = 366f;
    private const float HeaderInset = 18f;
    private const float ChapterButtonWidth = 128f;
    private const float ChapterButtonHeight = 52f;
    private const float ChapterRowHeight = 54f;
    private const float StageSpacing = 205f;
    private const float RouteMargin = 132f;
    private const int ChaptersPerPage = 5;
    private static readonly string[] Lines = { "Character", "Weapon", "Outfit" };
    private static readonly string[] LineNames = { "角色故事", "专武支线", "助手服装" };
    private static readonly Color Ink = new Color32(18, 24, 30, 230);
    private static readonly Color Paper = new Color32(255, 248, 228, 255);
    private static readonly Color Gold = new Color32(254, 211, 112, 255);
    private static readonly Color Dim = new Color32(204, 210, 213, 255);
    private static readonly Color Cyan = new Color32(70, 216, 250, 255);

    [Serializable]
    private sealed class RouteLayouts
    {
        public RouteLayout[] Chapters;
    }

    [Serializable]
    private sealed class RouteLayout
    {
        public int FirstStage;
        public Vector2[] Points;
    }

    private static readonly Lazy<RouteLayout[]> RoutePlans = new Lazy<RouteLayout[]>(() =>
    {
        var asset = Resources.Load<TextAsset>("LocalStoryArt/RouteLayouts");
        return asset != null ? JsonUtility.FromJson<RouteLayouts>(asset.text)?.Chapters ?? Array.Empty<RouteLayout>() :
            Array.Empty<RouteLayout>();
    });

    private sealed class Chapter
    {
        internal readonly LocalStoryChapter[] Stages;
        internal Chapter(IEnumerable<LocalStoryChapter> stages) =>
            Stages = stages.OrderBy(stage => stage.RouteOrder == 0 ? stage.Id : stage.RouteOrder).ToArray();
        internal string Title => string.IsNullOrEmpty(Stages[0].StoryTitle) ? Stages[0].MenuLabel : Stages[0].StoryTitle;
        internal string Line => Stages[0].Line;
        internal int Cleared => Stages.Count(stage => LocalStoryMenu.Progress(stage.Id)?.stars > 0);
    }

    private UIFont font;
    private UIAtlas atlas;
    private UIAtlas numberAtlas;
    private GameObject thumbnailPrefab;
    private Material solid;
    private Camera uiCamera;
    private Chapter[] chapters;
    private Chapter current;
    private Transform layout, map, route, drawer, chrome, header, footer;
    private UITexture landscape, scrollThumb;
    private Texture2D defaultLandscape;
    private BoxCollider pageHit, panHit, drawerHit, sidebarHit;
    private UITexture drawerShade, drawerPaper;
    private UISprite drawerSurface;
    private Transform sidebar, chapterEntries, chapterPaging;
    private UILabel heading, completion;
    private Transform chapterButton;
    private UISprite chapterChevron;
    private GameObject previousMap, nextMap, scrollTrack;
    private float offset, limit, routeWidth, mapWidth, mapHeight;
    private int listPage;
    private int drawerLine;
    private bool expanded;
    private UIRoot uiRoot;
    private Rect lastCameraPixels, lastSafePixels;
    private Matrix4x4 lastProjection, lastPageMatrix, lastCameraMatrix;
    private int canvasRevision = -1;
    private bool mobileLayout;
    private Vector2 stageInsets;
    private Rect viewportBounds, safeBounds;
    private float drawerHeight, drawerTopInset;
    private Transform currentActor;
    private UICamera.MouseOrTouch panTouch;
    private float panStartX, panLastX;
    private bool panning;
    private bool mousePress, mousePanning;
    private float mouseStartX, mouseLastX;
    private int mouseDragFrame = -1;

    internal int FirstStage => current.Stages[0].Id;
    internal int FocusStage { get; private set; }

    internal static void Open(string line, LocalStoryChapter focus = null)
    {
        if (!LocalStoryMenu.RequireOpen()) return;
        var chapters = LocalStoryChapter.All.Where(stage => LocalStoryChapter.IsVisible(stage) && !stage.Trial && !stage.Exhibition).OrderBy(stage => stage.Id)
            .GroupBy(stage => (stage.Line, Key: string.IsNullOrEmpty(stage.StoryId) ? stage.Id.ToString() : stage.StoryId, stage.Act))
            .Select(group => new Chapter(group)).ToArray();
        var chapter = focus == null ? chapters.FirstOrDefault(row => row.Line == line) :
            chapters.FirstOrDefault(row => row.Stages.Contains(focus));
        if (chapter == null) return;
        var manager = GameObject.FindGameObjectWithTag("PageRoot")?.GetComponent<DialogManager>();
        if (manager == null) return;
        var existing = manager.GetDialog<LocalStoryMap>(DialogManager.SpaceCurrent);
        if (existing != null && !existing.GonnaHide)
        {
            existing.SetChapter(chapter.Stages[0].Id, focus?.Id ?? 0);
            return;
        }

        var space = manager.GetCurrentSpace(DialogType.PAGE, DialogManager.SpaceCurrent);
        int index = DialogManager.ChildrenCount(space);
        var page = Child(space.transform, "LocalStoryMap", 0, 0,
            index * DialogManager.SPACE_OF_EACH_DIALOG - 50).gameObject;
        page.layer = LayerMask.NameToLayer("GUI");
        var view = page.AddComponent<LocalStoryMap>();
        view.Type = DialogType.PAGE;
        view.SpaceID = manager.CurActiveSpaceID;
        view.PositionIndex = index;
        view.GuiHandler = new DialogGUIHandler();
        view.SetHud(false, false, false, false, false, false, false);
        view.SetGNB(false);
        view.Initialize(chapters, chapter, focus?.Id ?? 0);
        view.DoShow();
        LocalUiPageCanvas.SuppressTownChrome(view, true);
    }

    internal static void CloseForBattlePreview()
    {
        Dialog.GetDialog<LocalStoryMap>(DialogManager.SpaceCurrent)?.DoHide();
    }

    private void Initialize(Chapter[] rows, Chapter chapter, int focus)
    {
        font = Resources.Load<GameObject>("fonts/NotoSansBold_30").GetComponent<UIFont>();
        atlas = Resources.Load<GameObject>("atlas/UI_Atlas")?.GetComponent<UIAtlas>();
        numberAtlas = Resources.Load<GameObject>("atlas/UI_Indicator_Num")?.GetComponent<UIAtlas>();
        thumbnailPrefab = Resources.Load<GameObject>("prefabs/card/CardFrameThumbnail");
        solid = new Material(Shader.Find("Unlit/Transparent Colored"))
        {
            hideFlags = HideFlags.DontSave,
            mainTexture = Texture2D.whiteTexture
        };
        chapters = rows;
        uiRoot = NGUITools.FindInParents<UIRoot>(gameObject);
        uiCamera = NGUITools.FindCameraForLayer(gameObject.layer);
        layout = Child(transform, "StoryLayout");
        LocalUiViewport.Content(layout.gameObject);
        mobileLayout = Application.isMobilePlatform;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        var launchOptions = Environment.GetCommandLineArgs();
        mobileLayout |= launchOptions.Contains("-bnsm-probe") && launchOptions.Contains("-bnsm-story-mobile-layout");
#endif
        defaultLandscape = Resources.Load<Texture2D>("texture/bg/BG_GuildBattleMap");
        var scenery = Panel(layout, "MapLandscape", 0, 0, -15);
        landscape = RectWidget(scenery, 0, 0, 1, 1, Color.white, 0, defaultLandscape);
        pageHit = InputSurface(scenery, "PageSurface", 0, 0, 1, 1, 0).GetComponent<BoxCollider>();
        map = Panel(layout, "MapWindow", 0, 0, -25);
        var viewport = map.GetComponent<UIPanel>();
        viewport.clipping = UIDrawCall.Clipping.SoftClip;
        viewport.clipSoftness = new Vector2(5, 1);
        panHit = PanSurface(map, "PanSurface", 0, 0, 1, 1, -1).GetComponent<BoxCollider>();
        route = Child(map, "Route");
        chrome = Panel(layout, "MapControls", 0, 0, -52);
        header = Panel(layout, "Header", 0, 0, -118);
        footer = Child(chrome, "Footer");
        var backButton = Child(header, "CloseMap", 34, -32);
        Sprite(backButton, atlas, "UI_Btn_Back", 0, 0, 53, 53, 8);
        InputSurface(backButton, "Hit", 0, 0, 67, 65, -4).onClick = _ => DoHide();
        Sprite(header, atlas, "UI_Common_Ink_01", 284, -34, 430, 76, 1).color = Ink;
        heading = Label(header, "ChapterTitle", 284, -24, 28, "", Paper, 380);
        completion = Label(header, "ChapterProgress", 284, -52, 16, "", Dim);
        var chapterLabel = Button(header, "ChapterToggle", 0, 0, ChapterButtonWidth, ChapterButtonHeight, "章节", ToggleDrawer);
        chapterButton = chapterLabel.transform.parent;
        chapterLabel.transform.localPosition += Vector3.left * 11;
        chapterChevron = Sprite(chapterButton, atlas, "UI_Btn_Arrow_White", 30, 0, 10, 15, 7);
        bountyButton = Button(header, "BountyToggle", 0, 0, 128, ChapterButtonHeight, "悬赏簿", OpenBountyBoard).transform.parent;
        scrollTrack = Child(footer, "RouteTrack").gameObject;
        RectWidget(scrollTrack.transform, 0, 0, 180, 4, Ink, 1);
        scrollThumb = RectWidget(scrollTrack.transform, 0, 0, 180, 4, Cyan, 2);
        previousMap = RouteArrow("PreviousStages", -1);
        nextMap = RouteArrow("NextStages", 1);
        Resize();
        ShowChapter(chapter, focus);
    }

    public override void DoHide()
    {
        if (GonnaHide) return;
        base.DoHide();
        gameObject.SetActive(false);
        transform.SetParent(null, false);
        Destroy(gameObject);
    }

    public override bool ProcessEsc()
    {
        if (bountyLayer != null)
        {
            CloseBountyBoard();
            return true;
        }
        if (expanded) CollapseDrawer();
        else DoHide();
        return true;
    }

    private void LateUpdate()
    {
        Resize();
        if (!mobileLayout) ReadDesktopPan();
        if (panTouch?.pressStarted == true) PanToPointer(panTouch);
        else panTouch = null;
    }

    private void Resize()
    {
        if (uiCamera == null || GonnaHide) return;
        if (uiRoot != null) LocalUiLayoutRuntime.PrepareRoot(uiRoot);
        int revision = uiRoot != null && LocalUiLayoutRuntime.Enabled ? LocalUiLayoutRuntime.Metrics(uiRoot).Revision : 0;
        var cameraPixels = uiCamera.pixelRect;
        var safe = Screen.safeArea;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR
        if (mobileLayout && !Application.isMobilePlatform)
            safe = Rect.MinMaxRect(safe.xMin + safe.width * .065f, safe.yMin + safe.height * .055f,
                safe.xMax - safe.width * .035f, safe.yMax - safe.height * .03f);
#endif
        var pixels = Rect.MinMaxRect(Mathf.Max(cameraPixels.xMin, safe.xMin), Mathf.Max(cameraPixels.yMin, safe.yMin),
            Mathf.Min(cameraPixels.xMax, safe.xMax), Mathf.Min(cameraPixels.yMax, safe.yMax));
        if (pixels.width < 1 || pixels.height < 1) pixels = cameraPixels;
        if (mobileLayout)
        {
            float margin = Mathf.Min(pixels.width, pixels.height) * .016f;
            pixels = Rect.MinMaxRect(pixels.xMin + margin, pixels.yMin + margin, pixels.xMax - margin, pixels.yMax - margin);
        }
        var projection = uiCamera.projectionMatrix;
        var cameraMatrix = uiCamera.worldToCameraMatrix;
        var pageMatrix = transform.localToWorldMatrix;
        if (pixels == lastSafePixels && cameraPixels == lastCameraPixels && revision == canvasRevision &&
            projection == lastProjection && cameraMatrix == lastCameraMatrix && pageMatrix == lastPageMatrix) return;
        lastSafePixels = pixels;
        lastCameraPixels = cameraPixels;
        lastProjection = projection;
        lastCameraMatrix = cameraMatrix;
        lastPageMatrix = pageMatrix;
        canvasRevision = revision;
        Rect screen = ProjectPixels(cameraPixels);
        Rect safeView = ProjectPixels(pixels);
        // Fit the authored map at 100%. The measured root already grows in logical
        // units at lower densities, so preserve the user's scale in the fitted size.
        float density = !mobileLayout && LocalUiScale.Scales(uiRoot) ? LocalUiScale.EffectivePercent * .01f : 1f;
        float scale = Mathf.Max(.05f, Mathf.Min(safeView.width / 860f, safeView.height / 565f) * density);
        layout.localScale = new Vector3(scale, scale, mobileLayout ? Mathf.Min(scale, .25f) : scale);
        screen = new Rect(screen.position / scale, screen.size / scale);
        safeView = new Rect(safeView.position / scale, safeView.size / scale);
        Rect view = Rect.MinMaxRect(screen.xMin, safeView.yMin + 20, screen.xMax, safeView.yMax - 88);
        viewportBounds = screen;
        safeBounds = safeView;

        SetSurface(landscape, screen);
        SetCollider(pageHit, screen);
        header.localPosition = new Vector3(safeView.xMin + 6, safeView.yMax - 4, header.localPosition.z);
        // Leave room for the desktop F10 button, which is drawn in physical pixels.
        float chapterTop = mobileLayout ? 12 : Mathf.Max(16, 34 * screen.height / cameraPixels.height);
        drawerTopInset = chapterTop + ChapterButtonHeight + 10;
        chapterButton.localPosition = new Vector3(safeView.width - 6 - HeaderInset - ChapterButtonWidth * .5f,
            4 - chapterTop - ChapterButtonHeight * .5f, 0);
        bountyButton.localPosition = chapterButton.localPosition + Vector3.left * 138;
        footer.localPosition = new Vector3(safeView.center.x, safeView.yMin + 24, 0);
        previousMap.transform.localPosition = new Vector3(safeView.xMin - safeView.center.x + 42, 44, 0);
        nextMap.transform.localPosition = new Vector3(safeView.xMax - safeView.center.x - 42, 44, 0);

        float left = Mathf.Max(0, safeView.xMin - screen.xMin);
        float right = Mathf.Max(0, screen.xMax - safeView.xMax);
        float oldCenter = RouteCenter(mapWidth);
        map.localPosition = new Vector3(view.center.x, view.center.y, -25);
        mapWidth = view.width;
        mapHeight = view.height;
        map.GetComponent<UIPanel>().clipRange = new Vector4(0, 0, mapWidth, mapHeight);
        panHit.size = new Vector3(mapWidth, mapHeight, .25f);
        stageInsets = new Vector2(left, right);
        if (current != null)
        {
            UpdateRouteBounds();
            Scroll(oldCenter - RouteCenter(mapWidth));
        }
        ResizeDrawer();
        ResizeBountyBoard();
    }

    private Rect ProjectPixels(Rect pixels)
    {
        float distance = uiCamera.WorldToScreenPoint(transform.position).z;
        var lower = transform.InverseTransformPoint(uiCamera.ScreenToWorldPoint(new Vector3(pixels.xMin, pixels.yMin, distance)));
        var upper = transform.InverseTransformPoint(uiCamera.ScreenToWorldPoint(new Vector3(pixels.xMax, pixels.yMax, distance)));
        return Rect.MinMaxRect(Mathf.Min(lower.x, upper.x), Mathf.Min(lower.y, upper.y),
            Mathf.Max(lower.x, upper.x), Mathf.Max(lower.y, upper.y));
    }

    private static void SetSurface(UITexture widget, Rect rect)
    {
        var position = widget.transform.localPosition;
        widget.transform.localPosition = new Vector3(rect.center.x, rect.center.y, position.z);
        widget.transform.localScale = new Vector3(rect.width, rect.height, 1);
    }

    private static void SetCollider(BoxCollider collider, Rect rect)
    {
        collider.center = rect.center;
        collider.size = new Vector3(rect.width, rect.height, .25f);
    }

    private void ResizeDrawer()
    {
        if (drawer == null || !expanded) return;
        SetSurface(drawerShade, viewportBounds);
        SetCollider(drawerHit, viewportBounds);
        float height = drawerHeight;
        sidebar.localPosition = new Vector3(safeBounds.xMax - HeaderInset - DrawerWidth * .5f, safeBounds.yMax - drawerTopInset, -5);
        SetSurface(drawerPaper, new Rect(-DrawerWidth * .5f + 6, -height + 6, DrawerWidth - 12, height - 12));
        drawerSurface.transform.localPosition = new Vector3(0, -height * .5f, 1);
        drawerSurface.transform.localScale = new Vector3(DrawerWidth, height, 1);
        SetCollider(sidebarHit, new Rect(-DrawerWidth * .5f, -height, DrawerWidth, height));
        chapterPaging.localPosition = new Vector3(0, -height + 26, 0);
    }

    private void SetChapter(int firstId, int focus) =>
        ShowChapter(chapters.First(row => row.Stages[0].Id == firstId), focus);

    private void ShowChapter(Chapter chapter, int focus)
    {
        current = chapter;
        string mapArt = chapter.Stages[0].MapArt;
        landscape.mainTexture = (string.IsNullOrEmpty(mapArt) ? null : Resources.Load<Texture2D>("LocalStoryArt/" + mapArt)) ?? defaultLandscape;
        expanded = false;
        UpdateDrawer();
        heading.text = chapter.Title;
        completion.text = "已通关 " + chapter.Cleared + " / " + chapter.Stages.Length;
        var oldRoute = route;
        oldRoute.gameObject.SetActive(false);
        Destroy(oldRoute.gameObject);
        route = Child(map, "Route", 0, 0, -5);

        var stages = chapter.Stages;
        if (!stages.Any(stage => stage.Id == focus))
            focus = (stages.FirstOrDefault(stage => LocalStoryMenu.Progress(stage.Id) is { unlocked: true, stars: 0 }) ??
                stages.LastOrDefault(stage => LocalStoryMenu.Progress(stage.Id)?.unlocked == true) ?? stages[0]).Id;
        FocusStage = focus;
        currentActor = null;
        var authored = RoutePlans.Value.FirstOrDefault(plan => plan.FirstStage == stages[0].Id)?.Points;
        var points = new Dictionary<int, Vector2>();
        for (int i = 0; i < stages.Length; i++)
        {
            Vector2 point = authored?.Length == stages.Length ? authored[i] :
                new Vector2(i * StageSpacing, stages.Length == 1 ? -15 : -56 + 65f * i / (stages.Length - 1));
            point.x += RouteMargin;
            points.Add(stages[i].Id, point);
        }
        routeWidth = points.Values.Max(point => point.x) + RouteMargin;
        for (int i = 1; i < stages.Length; i++)
        {
            var stage = stages[i];
            if (points.TryGetValue(stage.PreviousStage, out var previous))
                DrawTrail(previous, points[stage.Id], (LocalStoryMenu.Progress(stage.Id)?.stars ?? 0) > 0);
        }

        for (int i = 0; i < stages.Length; i++)
            DrawStage(stages[i], i + 1, points[stages[i].Id]);

        offset = 0;
        UpdateRouteBounds();
        Scroll(points[focus].x - (mapWidth - stageInsets.x - stageInsets.y) * .5f);
    }

    private float RouteCenter(float width) => (width - stageInsets.x - stageInsets.y) * .5f;

    private void UpdateRouteBounds() => limit = Mathf.Max(0, routeWidth - 2 * RouteCenter(mapWidth));

    private void DrawTrail(Vector2 from, Vector2 to, bool cleared)
    {
        Vector2 middle = (from + to) * .5f;
        Vector2 direction = to - from;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        var path = Child(route, "StageTrail", middle.x, middle.y);
        path.localRotation = Quaternion.Euler(0, 0, angle);
        RectWidget(path, 0, -2, direction.magnitude, 17, new Color(0, 0, 0, .4f), 1);
        RectWidget(path, 0, 0, direction.magnitude, 12, cleared ? Cyan : Paper, 2);
    }

    private void DrawStage(LocalStoryChapter stage, int number, Vector2 point)
    {
        var state = LocalStoryMenu.Progress(stage.Id);
        bool open = state?.unlocked == true;
        bool focused = stage.Id == FocusStage && open;
        var node = Child(route, "StoryStage" + stage.Id, point.x, point.y, -2);
        var hit = PanSurface(node, "StageHit", stage.Boss && focused ? -27 : 0,
            stage.Boss ? 45 : focused ? 31 : -2, stage.Boss && focused ? 154 : 103,
            stage.Boss ? 165 : focused ? 150 : 84, -4);
        hit.onClick = _ =>
        {
            if (GonnaHide) return;
            if (UICamera.currentTouch != null && !mobileLayout)
            {
                ReadDesktopPan();
                if (mouseDragFrame == Time.frameCount || UICamera.currentTouch.dragged != hit.gameObject) return;
            }
            if (!open)
            {
                CollapseDrawer();
                NoticeDialog.DoModal(LocalStoryMenu.LockReason(stage), null, true, false, stage.Title, true);
                return;
            }
            LocalStoryMenu.OpenChapter(stage);
        };
        var pin = Child(node, "StagePin", 0, 0);
        Sprite(pin, atlas, stage.Boss ? "UI_Indicator_Board_Normal02" : "UI_Indicator_Board_Normal01",
            0, 0, stage.Boss ? 88 : 76, stage.Boss ? 65 : 51, 4);
        if (open)
        {
            string numeral = "Field_indicator_" + number.ToString("00");
            float numeralY = stage.Boss ? 4 : 8;
            if (numberAtlas != null && numberAtlas.GetSprite(numeral) != null)
                Sprite(pin, numberAtlas, numeral, 0, numeralY, 43.2f, 24, 7).color = stage.Boss ? Paper : new Color32(14, 104, 137, 255);
            else
                Label(pin, "StageNumber", 0, numeralY, 23, number.ToString(), stage.Boss ? Paper : new Color32(14, 104, 137, 255), 64);
        }
        else
            Sprite(pin, atlas, "UI_Icon_lock", 0, 4, 19, 22, 7).color = new Color32(11, 107, 142, 255);

        if (stage.Boss) DrawBossPortrait(pin, stage);
        int stars = (int)(state?.stars ?? 0);
        if (open)
            Sprite(pin, atlas, stars == 0 ? "UI_IndicatorLevelStarShadowAll" : "UI_Indicator_Star" + Mathf.Clamp(stars, 1, 3),
                0, -25, 51, 19, 7);
        if (focused)
        {
            Sprite(pin, atlas, "UI_PositionIndicator", 0, -45, 26, 21, 7);
            DrawCurrentActor(pin, stage.Boss);
        }
        if (state?.canSweep == true)
            Label(pin, "SweepStatus", 0, focused ? -68 : -49, 15, "扫荡 " + state.sweepsLeft + "/" + stage.DailySweeps, Paper);
        if (stage.StoryId == "extremeForge")
            Label(pin, "ForgeRoute", 0, focused ? -69 : -48, 17, stage.Title, Paper, 200);
    }

    private void DrawBossPortrait(Transform pin, LocalStoryChapter stage)
    {
        Label(pin, "BossTitle", 0, 116, 20, "魔王", Gold);
        if (thumbnailPrefab == null) return;
        var battle = Singleton<DataTable>.Instance.LoadBattleStageInfo(stage.Id, GAME_DIFFICULTY.DIFFICULTY_NORMAL);
        var boss = battle?.WaveList.OrderByDescending(wave => wave.Id)
            .SelectMany(wave => wave.MobCardInfoList).FirstOrDefault(mob => mob.BossMob && mob.MainMob);
        if (boss == null) return;
        var portrait = Instantiate(thumbnailPrefab, pin, false);
        portrait.name = "BossPortrait";
        portrait.transform.localPosition = new Vector3(0, 68, -3);
        portrait.transform.localScale = Vector3.one * .65f;
        Utils.SetLayerRecursively(portrait, LayerMask.LayerToName(gameObject.layer));
        var thumbnail = portrait.GetComponent<CardFrame>();
        var card = new BscUserCardInfo { cardID = (uint)boss.CardId, cardLevel = (uint)boss.Level };
        card.UpdateData(false);
        if (card.cardData != null) thumbnail.SetFrame(card, true, false, false);
        foreach (var hit in portrait.GetComponentsInChildren<Collider>()) hit.enabled = false;
    }

    private void DrawCurrentActor(Transform pin, bool boss)
    {
        var leader = MonoSingleton<MainClient>.Instance.Player.NameCard?.leaderCardInfo;
        if (leader == null) return;
        var card = MonoSingleton<MainClient>.Instance.Player.GetCard(leader.cardSeq)?.cardData;
        if (card == null || string.IsNullOrEmpty(card.Minimi)) return;
        currentActor = Child(pin, "ActiveStageActor", boss ? -59 : 0, boss ? 12 : 18, -12);
        var actor = currentActor.gameObject.AddComponent<MinimiActor>();
        actor.classType = card.Class;
        actor.disableCollider = true;
        actor.SetMinimiPrefab(Global.minimiPrefabPath + card.Minimi);
        actor.Spawn();
        var model = actor.MinimiGameObject;
        if (model == null)
        {
            Destroy(currentActor.gameObject);
            currentActor = null;
            return;
        }
        foreach (var hit in model.GetComponentsInChildren<Collider>()) hit.enabled = false;
        foreach (var effect in model.GetComponentsInChildren<ParticleSystemRenderer>()) effect.enabled = false;
        foreach (var trail in model.GetComponentsInChildren<TrailRenderer>()) trail.enabled = false;
        // Use the native standing pose and face the map camera. Preview
        // animations can move the character away from the stage they mark.
        model.transform.localRotation = Quaternion.Euler(0, 176, 0);
        foreach (var animator in model.GetComponentsInChildren<Animator>())
            animator.applyRootMotion = false;
        var meshes = model.GetComponentsInChildren<SkinnedMeshRenderer>();
        if (meshes.Length == 0)
        {
            Destroy(currentActor.gameObject);
            currentActor = null;
            return;
        }
        Bounds bounds = meshes[0].bounds;
        foreach (var mesh in meshes) bounds.Encapsulate(mesh.bounds);
        Vector3 foot = currentActor.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
        Vector3 top = currentActor.InverseTransformPoint(new Vector3(bounds.center.x, bounds.max.y, bounds.center.z));
        model.transform.localPosition -= new Vector3(foot.x, foot.y, 0);
        currentActor.localScale = Vector3.one * (86f / Mathf.Max(1, top.y - foot.y));
    }

    private UIEventListener PanSurface(Transform parent, string name, float x, float y, float width, float height, float z)
    {
        var input = InputSurface(parent, name, x, y, width, height, z);
        input.onPress = (_, pressed) =>
        {
            var pointer = UICamera.currentTouch;
            if (pointer == null || !mobileLayout || GonnaHide) return;
            if (pressed && panTouch == null)
            {
                panTouch = pointer;
                panStartX = panLastX = pointer.pos.x;
                panning = false;
            }
            // With non-sticky NGUI input the pressed target can change while held.
            // Observe the final position before NGUI converts release into a click.
            else if (!pressed && pointer == panTouch && !pointer.pressStarted)
            {
                PanToPointer(pointer);
                panTouch = null;
            }
        };
        input.onDrag = (_, delta) =>
        {
            if (GonnaHide || uiCamera == null) return;
            if (UICamera.currentTouch == panTouch && panTouch != null) PanToPointer(panTouch);
            else if (UICamera.currentTouch == null) PanByPixels(delta.x);
        };
        input.onScroll = (_, delta) => Scroll(-delta * StageSpacing);
        return input;
    }

    private void PanToPointer(UICamera.MouseOrTouch pointer)
    {
        float x = pointer.pos.x;
        if (GonnaHide || expanded || (!panning && !HasPanDistance(x - panStartX))) return;
        panning = true;
        pointer.clickNotification = UICamera.ClickNotification.None;
        PanByPixels(x - panLastX);
        panLastX = x;
    }

    private bool HasPanDistance(float pixels) =>
        Mathf.Abs(pixels) >= Mathf.Max(7f, uiCamera.pixelWidth * .006f);

    private void ReadDesktopPan()
    {
        if (GonnaHide || expanded || uiCamera == null)
        {
            mousePress = false;
            return;
        }
        Vector3 position = Input.mousePosition;
        if (!mousePress && Input.GetMouseButtonDown(0))
        {
            var hit = new RaycastHit();
            if (!UICamera.Raycast(position, ref hit) || !hit.collider.transform.IsChildOf(map)) return;
            mousePress = true;
            mousePanning = false;
            mouseStartX = mouseLastX = position.x;
        }
        if (!mousePress) return;
        if (mousePanning || HasPanDistance(position.x - mouseStartX))
        {
            mousePanning = true;
            mouseDragFrame = Time.frameCount;
            PanByPixels(position.x - mouseLastX);
            mouseLastX = position.x;
        }
        if (!Input.GetMouseButton(0)) mousePress = false;
    }

    private void PanByPixels(float pixels)
    {
        var origin = uiCamera.WorldToScreenPoint(layout.position);
        var step = uiCamera.WorldToScreenPoint(layout.TransformPoint(Vector3.right));
        Scroll(-pixels / Mathf.Max(.01f, Mathf.Abs(step.x - origin.x)));
    }

    private void Scroll(float change)
    {
        if (GonnaHide) return;
        offset = Mathf.Clamp(offset + change, 0, limit);
        var position = route.localPosition;
        float visibleWidth = 2 * RouteCenter(mapWidth);
        position.x = -mapWidth * .5f + stageInsets.x - offset + Mathf.Max(0, visibleWidth - routeWidth) * .5f;
        route.localPosition = position;
        float fraction = limit > 0 ? offset / limit : 0;
        // Cover at the original atlas ratio and pan slowly behind the route.
        var shape = landscape.transform.localScale;
        float ratio = (landscape.mainTexture.width / (float)landscape.mainTexture.height) * shape.y / shape.x;
        float zoom = limit > 0 ? .96f : 1;
        float uvWidth = zoom * Mathf.Min(1, 1 / ratio);
        float uvHeight = uvWidth * ratio;
        float pan = limit > 0 ? fraction : .5f;
        var uv = new Rect((1 - uvWidth) * pan, (1 - uvHeight) * .5f, uvWidth, uvHeight);
        landscape.uvRect = uv;
        previousMap.SetActive(offset > .01f);
        nextMap.SetActive(offset < limit - .01f);
        scrollTrack.SetActive(limit > 0);
        float scrollWidth = Mathf.Min(180, 180 * visibleWidth / routeWidth);
        scrollThumb.transform.localScale = new Vector3(scrollWidth, 4, 1);
        scrollThumb.transform.localPosition = new Vector3((180 - scrollWidth) * (fraction - .5f), 0, 0);
        if (currentActor != null)
        {
            float x = route.localPosition.x + currentActor.parent.parent.localPosition.x + currentActor.localPosition.x;
            currentActor.gameObject.SetActive(Mathf.Abs(x) <= mapWidth * .5f - 42);
        }
    }

    private void ToggleDrawer()
    {
        if (GonnaHide) return;
        expanded = !expanded;
        drawerLine = Array.IndexOf(Lines, current.Line);
        listPage = Array.IndexOf(chapters.Where(row => row.Line == current.Line).ToArray(), current) / ChaptersPerPage;
        UpdateDrawer();
    }

    private void CollapseDrawer()
    {
        if (!expanded) return;
        expanded = false;
        UpdateDrawer();
    }

    private void UpdateDrawer()
    {
        if (drawer != null)
        {
            drawer.gameObject.SetActive(false);
            Destroy(drawer.gameObject);
        }
        chapterChevron.transform.localRotation = Quaternion.Euler(0, 0, expanded ? 90 : -90);
        if (!expanded) return;
        drawer = Panel(layout, "ChapterDrawer", 0, 0, -90);
        var closeDrawer = InputSurface(drawer, "DismissDrawer", 0, 0, 1, 1, 0);
        closeDrawer.onClick = _ => CollapseDrawer();
        drawerHit = closeDrawer.GetComponent<BoxCollider>();
        drawerShade = RectWidget(drawer, 0, 0, 1, 1, new Color(0, 0, 0, .26f), 0);
        sidebar = Panel(drawer, "ChapterList", 0, 0, -5);
        sidebarHit = InputSurface(sidebar, "DrawerSurface", 0, 0, 1, 1, 0).GetComponent<BoxCollider>();
        var backing = Panel(sidebar, "ChapterBacking", 0, 0, 2);
        drawerPaper = RectWidget(backing, 0, 0, 1, 1, new Color32(222, 221, 207, 248), 0);
        drawerSurface = Sprite(backing, atlas, "UI_Common_PopupBg", 0, 0, 1, 1, 1);
        drawerSurface.type = UISprite.Type.Sliced;
        chapterEntries = Child(sidebar, "ChapterEntries");
        chapterPaging = Child(sidebar, "ChapterPaging");
        for (int i = 0; i < Lines.Length; i++)
        {
            int tab = i;
            Button(chapterEntries, "StoryLine" + Lines[i], (i - 1) * 110, -39, 106, 48, LineNames[i], () =>
            {
                drawerLine = tab;
                listPage = 0;
                UpdateDrawer();
            }, tab == drawerLine);
        }
        var rows = chapters.Where(row => row.Line == Lines[drawerLine]).ToArray();
        int pages = Mathf.CeilToInt((float)rows.Length / ChaptersPerPage);
        var visibleRows = rows.Skip(listPage * ChaptersPerPage).Take(ChaptersPerPage).ToArray();
        drawerHeight = visibleRows.Length == 0 ? 144 : 68 + visibleRows.Length * ChapterRowHeight + (pages > 1 ? 50 : 12);
        for (int i = 0; i < visibleRows.Length; i++)
        {
            var row = visibleRows[i];
            var entry = Button(chapterEntries, "StoryChapter" + row.Stages[0].Id, 0, -95 - i * ChapterRowHeight, 334, 50,
                row.Title, () => ShowChapter(row, 0), row == current);
            entry.transform.localPosition += Vector3.up * 9;
            Label(entry.transform.parent, "Progress", 0, -11, 15, row.Cleared + " / " + row.Stages.Length, Dim);
        }
        if (rows.Length == 0)
        {
            var empty = Label(chapterEntries, "EmptyLine", 0, -122, 21, "暂无开放篇章", Ink);
            empty.effectStyle = UILabel.Effect.None;
        }
        if (pages > 1)
        {
            if (listPage > 0) ChapterPageArrow("PreviousChapters", -1);
            var page = Label(chapterPaging, "ChapterPage", 0, 0, 17, (listPage + 1) + " / " + pages, Ink);
            page.effectStyle = UILabel.Effect.None;
            if (listPage < pages - 1) ChapterPageArrow("NextChapters", 1);
        }
        ResizeDrawer();
    }

    private UILabel Button(Transform parent, string name, float x, float y, float width, float height,
        string text, Action onClick, bool selected = false)
    {
        var button = Child(parent, name, x, y);
        var frame = Child(button, "ButtonSurface");
        // The round ends of this nine-slice use the full 60-unit source height.
        // Resize the surface as a unit so its border cannot outgrow the collider.
        frame.localScale = new Vector3(1, height / 60f, 1);
        var background = Sprite(frame, atlas, "UI_Field_LevelSelectBtn01", 0, 0, width, 60, 2);
        background.type = UISprite.Type.Sliced;
        background.color = selected ? new Color32(19, 101, 128, 255) : new Color32(31, 48, 57, 255);
        var label = Label(button, "Label", 0, 0, 19, text, Paper, (int)width - 8);
        InputSurface(button, "Hit", 0, 0, width, height, -2).onClick = _ => { if (!GonnaHide) onClick(); };
        return label;
    }

    private void ChapterPageArrow(string name, int direction)
    {
        var arrow = Child(chapterPaging, name, direction * 142, 0);
        Sprite(arrow, atlas, "UI_Field_LevelSelectBtn01", 0, 0, 46, 40, 2).color = Ink;
        var graphic = Sprite(arrow, atlas, "UI_Btn_Arrow_White", 0, 0, 12, 19, 7);
        if (direction < 0) graphic.transform.localRotation = Quaternion.Euler(0, 0, 180);
        InputSurface(arrow, "Hit", 0, 0, 48, 44, -2).onClick = _ =>
        {
            if (GonnaHide) return;
            listPage += direction;
            UpdateDrawer();
        };
    }

    private GameObject RouteArrow(string name, int direction)
    {
        var arrow = Child(footer, name);
        var graphic = Sprite(arrow, atlas, "UI_Btn_Arrow", 0, 0, 28, 43, 6);
        if (direction < 0) graphic.transform.localRotation = Quaternion.Euler(0, 0, 180);
        InputSurface(arrow, "Hit", 0, 0, 66, 65, -3).onClick = _ => Scroll(direction * mapWidth * .72f);
        return arrow.gameObject;
    }

    private static UIEventListener InputSurface(Transform parent, string name, float x, float y, float width, float height, float z)
    {
        var input = Child(parent, name, x, y, z).gameObject;
        var hit = input.AddComponent<BoxCollider>();
        hit.size = new Vector3(width, height, .25f);
        return UIEventListener.Get(input);
    }

    private static Transform Child(Transform parent, string name, float x = 0, float y = 0, float z = 0)
    {
        var node = NGUITools.AddChild(parent.gameObject);
        node.name = name;
        node.transform.localPosition = new Vector3(x, y, z);
        return node.transform;
    }

    private static Transform Panel(Transform parent, string name, float x, float y, float z)
    {
        var node = Child(parent, name, x, y, z);
        node.gameObject.AddComponent<UIPanel>();
        return node;
    }

    private UITexture RectWidget(Transform parent, float x, float y, float width, float height, Color color, int depth, Texture texture = null)
    {
        var node = Child(parent, "Surface", x, y);
        node.localScale = new Vector3(width, height, 1);
        var widget = node.gameObject.AddComponent<UITexture>();
        widget.pivot = UIWidget.Pivot.Center;
        if (texture == null) widget.material = solid;
        else
        {
            widget.shader = solid.shader;
            widget.mainTexture = texture;
        }
        widget.depth = depth;
        widget.color = color;
        return widget;
    }

    private UILabel Label(Transform parent, string name, float x, float y, float size, string text, Color color, int width = 0)
    {
        var node = Child(parent, name, x, y, -4);
        node.localScale = new Vector3(size, size, 1);
        var label = node.gameObject.AddComponent<UILabel>();
        label.font = font;
        label.pivot = UIWidget.Pivot.Center;
        label.depth = 8;
        label.lineWidth = width;
        label.color = color;
        if (color.maxColorComponent > .6f)
        {
            label.effectStyle = UILabel.Effect.Outline;
            label.effectColor = new Color(0, 0, 0, .85f);
        }
        label.text = text;
        return label;
    }

    private static UISprite Sprite(Transform parent, UIAtlas atlas, string name, float x, float y, float width, float height, int depth)
    {
        var node = Child(parent, name, x, y, -.18f * depth);
        var sprite = node.gameObject.AddComponent<UISprite>();
        sprite.atlas = atlas;
        sprite.spriteName = name;
        sprite.depth = depth;
        node.localScale = new Vector3(width, height, 1);
        return sprite;
    }

    private void OnDestroy()
    {
        if (solid != null) Destroy(solid);
    }
}
