using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using SonMat.Tank;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace SonMat.App
{
    /// <summary>
    /// 앱 화면 흐름 (시안 5종): 수조 → 촬영 → 처리 중 → 결과 확인 / 다시 찍기 → 수조.
    /// UI Toolkit 을 런타임에 코드로 구성한다 (기준 해상도 844×390, 높이 맞춤).
    ///
    /// 테스트용 실행 인자
    ///   -testImage &lt;경로&gt;   PC 에서 카메라 대신 이 사진을 미리보기·촬영에 쓴다
    ///   -testFlow             시작 후 자동으로 촬영 화면 → 셔터
    ///   -testAutoAdd          결과 화면에서 자동으로 "수조에 넣기"
    ///   -testScreen camera|list|settings|info
    ///   -testReset            저장된 내 물고기 기록 삭제
    /// </summary>
    public partial class AppController : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (FindAnyObjectByType<FishTank>() == null || FindAnyObjectByType<AppController>() != null) return;
            new GameObject("SonMatApp").AddComponent<AppController>();
        }

        enum View { Home, Camera, Processing, Result, Retake, Decorate, Tide }

        static readonly Dictionary<string, string> Archetypes = new()
        {
            ["gamseongdom"] = "compressed", ["ureok"] = "rockfish", ["gwangeo"] = "flatfish",
            ["godeungeo"] = "fusiform", ["nongeo"] = "fusiform",
        };
        static readonly Dictionary<string, int> DefaultLength = new()
        {
            ["gamseongdom"] = 35, ["ureok"] = 32, ["gwangeo"] = 45, ["godeungeo"] = 32, ["nongeo"] = 55,
        };
        static readonly string[] AllSpecies = { "gamseongdom", "ureok", "gwangeo", "godeungeo", "nongeo" };

        UIDocument doc;
        VisualElement root, backdrop, layer, overlay, toastHost;
        View view;
        Rect lastSafe;

        // 가로·세로 화면 (패널 기준: 가로 844×390, 세로 390×844 — 짧은 변을 390 으로 맞춘다)
        PanelSettings panelSettings;
        bool portrait;
        string lastErrorMessage;
        readonly int[] stepState = new int[3];
        readonly string[] stepNote = new string[3];
        float progressValue;
        VisualElement previewStage;
        bool tankPress, tankPanning, decorPanning;
        Vector2 pressPos;
        float lastPanX;
        const float ShopSheetH = 330; // 세로 화면 상점 (아래쪽 시트) 높이

        float LayerW => layer != null && layer.layout.width > 0 ? layer.layout.width : (portrait ? 390f : 844f);
        float LayerH => layer != null && layer.layout.height > 0 ? layer.layout.height : (portrait ? 844f : 390f);

        // 촬영 데이터
        WebCamTexture webcam;
        Texture2D testImage;
        Texture2D photo;
        byte[] photoJpg;
        CatchResult result;
        Texture2D cutout;
        string chosenSpecies;
        bool chosenManually;
        float lengthCm;
        bool lengthTouched;
        Coroutine processing;

        // 수조 화면
        Label countLabel;
        VisualElement infoCard;
        VisualElement followBar;
        float infoHideAt;
        readonly Dictionary<string, Texture2D> catchThumbs = new();

        // ---------------- 시작 ----------------

        void Start()
        {
            if (Application.isMobilePlatform) Screen.fullScreen = true; // 내비게이션 바가 버튼을 가리지 않게
            Ui.LoadFonts();
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(844, 390);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f;
            panelSettings = settings;
            portrait = Screen.height > Screen.width;
            ApplyPanelScale();
            settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/DefaultTheme");
            settings.clearColor = false;

            doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = settings;
            root = doc.rootVisualElement;
            root.style.unityFontDefinition = Ui.Regular;
            root.pickingMode = PickingMode.Ignore;
            root.Fill(); // UIDocument 루트가 가로 0으로 잡히는 경우가 있어 명시적으로 늘린다

            backdrop = Ui.Box(root).Fill().Ignore();
            layer = Ui.Box(root).Fill().Ignore();
            overlay = Ui.Box(root).Fill().Ignore();
            toastHost = Ui.Box(root).Fill().Ignore();
            toastHost.style.alignItems = Align.Center;
            toastHost.style.justifyContent = Justify.FlexEnd;

            if (AppConfig.HasFlag("-testReset")) CatchStore.Clear();
            var testPath = AppConfig.Arg("-testImage");
            if (testPath != null && File.Exists(testPath))
            {
                testImage = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                testImage.LoadImage(File.ReadAllBytes(testPath));
            }

            StartCoroutine(RestoreCatches());
            ShowMain();
            StartCoroutine(TestDriver());
        }

        IEnumerator RestoreCatches()
        {
            while (FishTank.Instance == null || !FishTank.Instance.IsReady) yield return null;
            foreach (var r in CatchStore.LoadAll())
            {
                var tex = CatchStore.LoadTexture(r);
                if (tex == null) continue;
                catchThumbs[r.id] = tex;
                FishTank.Instance.AddCaughtFish(r.id, tex, r.species, r.archetype, r.lengthCm, r.aspect, r.DateText());
            }
            UpdateCount();
        }

        void ApplyPanelScale()
        {
            panelSettings.referenceResolution = portrait ? new Vector2Int(390, 844) : new Vector2Int(844, 390);
            panelSettings.match = portrait ? 0f : 1f;
        }

        /// <summary>화면을 돌리면 패널 기준을 바꾸고 지금 화면을 새 방향에 맞게 다시 그린다.</summary>
        void CheckOrientation()
        {
            bool p = Screen.height > Screen.width;
            if (p == portrait) return;
            portrait = p;
            ApplyPanelScale();
            lastSafe = default;
            CloseOverlay();
            HideInfo();
            switch (view)
            {
                case View.Home: ShowHome(); break;
                case View.Tide: ShowTide(); break;
                case View.Decorate: ShowDecorate(); break;
                case View.Camera: OpenCamera(); break;
                case View.Processing:
                {
                    var st = (int[])stepState.Clone(); var nt = (string[])stepNote.Clone(); float pv = progressValue;
                    ShowProcessing();
                    for (int i = 0; i < 3; i++) SetStep(i, st[i], nt[i]);
                    SetProgress(pv);
                    break;
                }
                case View.Result: ShowResult(); break;
                case View.Retake:
                    if (lastErrorMessage != null) ShowError(lastErrorMessage);
                    else if (result != null) ShowRetake(result);
                    break;
            }
        }

        /// <summary>수조 화면 터치: 짧게 누르면 물고기 정보, 세로 화면에서 옆으로 끌면 수조 둘러보기.</summary>
        void UpdateHomeInput()
        {
            Vector2 sp = Input.mousePosition;
            if (Input.touchCount >= 2) { tankPress = false; return; }
            if (Input.GetMouseButtonDown(0))
            {
                var pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                var picked = root.panel.Pick(pp);
                tankPress = picked == null || picked == root || picked == root.parent || picked == root.panel.visualTree;
                tankPanning = false;
                pressPos = sp;
                lastPanX = sp.x;
            }
            var tank = FishTank.Instance;
            if (tankPress && Input.GetMouseButton(0) && tank != null && tank.IsPortrait)
            {
                if (!tankPanning && Mathf.Abs(sp.x - pressPos.x) > Screen.width * 0.03f)
                {
                    tankPanning = true;
                    if (tank.FocusedFish != null) StopFollow();
                    HideInfo();
                }
                if (tankPanning) { tank.PanByPixels(sp.x - lastPanX); lastPanX = sp.x; }
            }
            if (tankPress && Input.GetMouseButtonUp(0))
            {
                tankPress = false;
                if (!tankPanning)
                {
                    var pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                    OnTankTap(sp, pp);
                }
                tankPanning = false;
            }
        }

        void Update()
        {
            CheckOrientation();
            TankAudio.Instance?.SetActive(view == View.Home || view == View.Decorate); // 수조가 보일 때만 소리
            ApplySafeArea();

            if (Input.GetKeyDown(KeyCode.Escape)) Back();

            if (view == View.Decorate && overlay.childCount == 0) UpdateDecorate();

            if (view == View.Home && overlay.childCount == 0) UpdateHomeInput();
            if (infoCard != null && Time.time > infoHideAt) HideInfo();
            if (view == View.Tide) UpdateTide();

            if (view == View.Camera && webcam != null && webcam.width > 100 && previewDirty)
            {
                previewDirty = false;
                preview?.MarkDirtyRepaint();
                ApplyPreviewRotation();
            }
        }

        void ApplySafeArea()
        {
            // 노치 등 화면 가림 영역만큼 좌우 여백 (가로 화면). 데스크톱에서는 safeArea 값이 믿을 수 없어 쓰지 않는다.
            if (!Application.isMobilePlatform && !AppConfig.HasFlag("-forceSafeArea")) return;
            var safe = Screen.safeArea;
            if (safe == lastSafe || safe.width <= 0 || safe.height <= 0 || Screen.height <= 0) return;
            lastSafe = safe;
            // 패널은 짧은 변 390 기준으로 맞춘다. 첫 프레임엔 root.layout 이 NaN 이라 쓰지 않는다.
            float k = 390f / Mathf.Min(Screen.width, Screen.height);
            float l = Mathf.Clamp(safe.xMin * k, 0, 60), r = Mathf.Clamp((Screen.width - safe.xMax) * k, 0, 60);
            float b = Mathf.Clamp(safe.yMin * k, 0, 60), t = Mathf.Clamp((Screen.height - safe.yMax) * k, 0, 60);
            layer.style.left = overlay.style.left = l;
            layer.style.right = overlay.style.right = r;
            layer.style.top = overlay.style.top = t;
            layer.style.bottom = overlay.style.bottom = b;
            if (AppConfig.HasFlag("-testDump")) Debug.Log($"[SonMat.ui] safe={safe} screen={Screen.width}x{Screen.height} root={root.layout} l={l} r={r} t={t} b={b}");
        }

        void Back()
        {
            if (overlay.childCount > 0) { CloseOverlay(); return; }
            if (view == View.Home && FishTank.Instance != null && FishTank.Instance.FocusedFish != null) { StopFollow(); return; }
            switch (view)
            {
                case View.Camera: ShowMain(); break;
                case View.Decorate: ShowHome(); break;
                case View.Result: case View.Retake: OpenCamera(); break;
                case View.Processing: break;
                default: Application.Quit(); break;
            }
        }

        void SetView(View v, bool tankVisible)
        {
            if (view == View.Camera && v != View.Camera) StopCamera();
            if (view == View.Decorate && v != View.Decorate) { SelectDecor(null); dragging = false; }
            if (v != View.Home) FishTank.Instance?.ClearFocus(instant: true);
            if (v != View.Tide && TideScene.Instance != null && TideScene.Instance.Visible) TideScene.Instance.Show(false);
            followBar = null;
            view = v;
            layer.Clear();
            backdrop.Clear();
            HideInfo();
            backdrop.Bg(tankVisible ? Color.clear : Ui.Deep);
            backdrop.pickingMode = tankVisible ? PickingMode.Ignore : PickingMode.Position;
        }

        // ================= 1. 내 수조 =================

        void ShowHome()
        {
            SetView(View.Home, true);
            StartView = "tank";

            var tank0 = FishTank.Instance;
            if (tank0 != null) { tank0.PortraitTopInset01 = 0.16f; tank0.PortraitBottomInset01 = 0.13f; }

            var top = Ui.Box(layer).Abs(portrait ? 16 : 20, 16, portrait ? 16 : 20).Row();
            top.style.justifyContent = Justify.SpaceBetween;
            top.pickingMode = PickingMode.Ignore;
            // 세로 화면은 두 줄: [로고 … 목록] / [수조|물때 … 꾸미기]
            VisualElement top2 = null;
            if (portrait)
            {
                top2 = Ui.Box(layer).Abs(16, 68, 16).Row();
                top2.style.justifyContent = Justify.SpaceBetween;
                top2.pickingMode = PickingMode.Ignore;
            }

            var logo = Ui.Pill(top, Ui.Glass, 8, 16).Bd(1, Ui.GlassBorder);
            logo.style.paddingLeft = 12;
            logo.Add(new Icon(Icon.Kind.Fish, 22, Ui.Hex("#FF9A6B")));
            Ui.Spacer(logo, 10);
            Ui.Text(logo, "손맛", 17, Ui.Ink, true);
            Ui.Spacer(logo, 10);
            countLabel = Ui.Text(logo, "", 13, Ui.Sub);
            UpdateCount();

            var right = Ui.Box(top).Row();
            var right2 = portrait ? top2 : right;
            ViewSwitch(right2, false);
            if (!portrait) Ui.Spacer(right, 10);
            var decoBtn = Ui.Btn(right2, ShowDecorate).H(44).R(22).Bg(Ui.Glass).Bd(1, Ui.GlassBorder).P(0, 16, 0, 12);
            decoBtn.Add(new Icon(Icon.Kind.Coral, 20, Ui.Hex("#FF9A6B")));
            Ui.Spacer(decoBtn, 6);
            Ui.Text(decoBtn, "꾸미기", 14, Ui.Ink, true);
            if (!portrait) Ui.Spacer(right, 10);
            // 소리 켜기/끄기
            var snd = TankAudio.Instance;
            Icon sndIcon = null;
            var sndBtn = Ui.Btn(right, () =>
            {
                var a = TankAudio.Instance;
                if (a == null) return;
                a.Muted = !a.Muted;
                sndIcon?.RemoveFromHierarchy();
                Toast(a.Muted ? "수조 소리를 껐어요" : "수조 소리를 켰어요");
                ShowHome();
            }).Size(44, 44).Round().Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            sndIcon = new Icon(snd != null && snd.Muted ? Icon.Kind.SoundOff : Icon.Kind.Sound, 20, Ui.Ink);
            sndBtn.Add(sndIcon);
            Ui.Spacer(right, 10);
            var listBtn = Ui.Btn(right, OpenList).Size(44, 44).Round().Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            listBtn.Add(new Icon(Icon.Kind.List, 20, Ui.Ink));

            var hint = Ui.Pill(layer, Ui.A(Ui.Glass, 0.6f), 8, 14).Abs(20, float.NaN, float.NaN, 18).Ignore();
            Ui.Text(hint, portrait ? "물고기를 누르면 정보 · 옆으로 밀어 둘러보기" : "물고기를 누르면 이름과 크기가 보여요", 12, Ui.Hex("#D5E6ED"));

            var fabRow = Ui.Box(layer).Abs(float.NaN, float.NaN, 20, 16).Row();
            if (!portrait)
            {
                var label = Ui.Pill(fabRow, Ui.Glass, 8, 14);
                label.pickingMode = PickingMode.Ignore;
                Ui.Text(label, "잡은 물고기 찍기", 13, Ui.Ink);
                Ui.Spacer(fabRow, 12);
            }
            var fab = Ui.Btn(fabRow, OpenCamera).Size(72, 72).Round().Bg(Ui.Coral).Bd(4, Ui.A(Color.white, 0.9f));
            fab.Add(new Icon(Icon.Kind.Camera, 30, Ui.CoralInk, 2.2f));

            // 먹이 주기 (테스트: 무제한) — 촬영 버튼 위
            var feedRow = Ui.Box(layer).Abs(float.NaN, float.NaN, portrait ? 16 : 20, 16 + 72 + 12).Row();
            var feed = Ui.Btn(feedRow, FeedFish).H(44).R(22).Bg(Ui.Glass).Bd(1, Ui.GlassBorder).P(0, 16, 0, 12);
            feed.Add(new Icon(Icon.Kind.Food, 20, Ui.Hex("#E8B36A")));
            Ui.Spacer(feed, 6);
            Ui.Text(feed, "먹이 주기", 14, Ui.Ink, true);

            var focused = FishTank.Instance != null ? FishTank.Instance.FocusedFish : null;
            if (focused != null) ShowFollowBar(focused);
        }

        bool fedOnce;

        /// <summary>사료 한 줌. 나중에 유료 아이템이나 시간 충전으로 바꿀 자리 (지금은 테스트라 무제한).</summary>
        void FeedFish()
        {
            var tank = FishTank.Instance;
            if (tank == null) return;
            tank.DropFood();
            if (!fedOnce) { fedOnce = true; Toast("테스트 모드 · 사료는 무제한이에요"); }
        }

        void UpdateCount()
        {
            if (countLabel == null) return;
            int n = FishTank.Instance != null ? FishTank.Instance.FishCount : 0;
            countLabel.text = $"내 수조 · {n}마리";
        }

        void OnTankTap(Vector2 screenPos, Vector2 panelPos)
        {
            var tank = FishTank.Instance;
            var fish = tank != null ? tank.PickAt(screenPos) : null;
            bool following = tank != null && tank.FocusedFish != null;
            if (fish == null) { HideInfo(); if (following) StopFollow(); return; }
            tank.StartleFish(fish, screenPos); // 파닥파닥
            if (following && fish != tank.FocusedFish) StartFollow(fish); // 따라가는 중에 다른 물고기를 누르면 그 물고기로
            ShowInfo(fish, panelPos);
        }

        // ---------- 물고기 따라가기 (목록에서 고르면 카메라가 확대해 따라가고 햇살이 비춘다) ----------

        void StartFollow(FishInfo fish)
        {
            var tank = FishTank.Instance;
            if (tank == null || fish == null) return;
            if (view != View.Home) ShowHome();
            tank.FocusFish(fish);
            HideInfo();
            ShowFollowBar(fish);
        }

        void StopFollow()
        {
            FishTank.Instance?.ClearFocus();
            followBar?.RemoveFromHierarchy();
            followBar = null;
        }

        void ShowFollowBar(FishInfo fish)
        {
            followBar?.RemoveFromHierarchy();
            followBar = Ui.Box(layer).Abs(0, portrait ? 124 : 70, 0).Row().Ignore();
            followBar.style.justifyContent = Justify.Center;
            var pill = Ui.Pill(followBar, Ui.A(Ui.Glass, 0.9f), 6, 8).Bd(1, Ui.A(Ui.Hex("#FFE7A8"), 0.55f));
            pill.style.alignItems = Align.Center;
            pill.style.paddingLeft = 10;
            if (fish.catchId != null && catchThumbs.TryGetValue(fish.catchId, out var tex))
            {
                var thumb = Ui.Box(pill).Size(48, 28).NoShrink();
                Ui.Picture(thumb, tex, ScaleMode.ScaleToFit).Fill();
                Ui.Spacer(pill, 8);
            }
            else
            {
                pill.Add(new Icon(Icon.Kind.Fish, 20, Ui.Hex("#FFE7A8")));
                Ui.Spacer(pill, 8);
            }
            var txt = Ui.Box(pill).Col();
            Ui.Text(txt, $"{fish.nameKo} · {Mathf.RoundToInt(fish.lengthCm)}cm", 14, Ui.Ink, true);
            Ui.Text(txt, "햇살이 따라가는 중", 11, Ui.Hex("#FFE7A8"));
            Ui.Spacer(pill, 12);
            var close = Ui.Btn(pill, StopFollow).Size(32, 32).Round().Bg(Ui.A(Color.white, 0.12f));
            close.Add(new Icon(Icon.Kind.Close, 14, Ui.Ink));
        }

        void ShowInfo(FishInfo fish, Vector2 panelPos)
        {
            HideInfo();
            infoCard = Ui.Box(layer).Col().W(176).R(14).Bg(Ui.A(Ui.Glass, 0.86f)).Bd(1, Ui.A(Color.white, 0.16f)).P(10, 12).Ignore();
            Ui.Text(infoCard, fish.nameKo, 15, Ui.Ink, true);
            Ui.Spacer(infoCard, 2);
            string when = fish.caughtByUser ? fish.dateText : "처음부터 있던 물고기";
            Ui.Text(infoCard, $"{Mathf.RoundToInt(fish.lengthCm)}cm · {when}", 12, Ui.Sub);
            if (fish.caughtByUser)
            {
                Ui.Spacer(infoCard, 2);
                Ui.Text(infoCard, "내가 잡은 물고기", 12, Ui.Link);
            }
            // 탭한 지점 위쪽에 띄우되 화면 밖으로 나가지 않게
            float w = layer.layout.width > 0 ? layer.layout.width : 844;
            float x = Mathf.Clamp(panelPos.x - 88 - layer.layout.x, 12, w - 188);
            float y = Mathf.Clamp(panelPos.y - 96 - layer.layout.y, portrait ? 124 : 70, LayerH - 110);
            infoCard.Abs(x, y);
            infoHideAt = Time.time + 4f;
        }

        void HideInfo()
        {
            infoCard?.RemoveFromHierarchy();
            infoCard = null;
        }

        // ================= 1-1. 수조 꾸미기 (상점 · 배치) =================

        const float ShopWidth = 272;
        DecorItem selectedDecor;
        bool dragging;
        Vector2 grabOffset;
        VisualElement decorBar, shopPanel, shopTab;
        Label decorCountLabel;
        bool shopOpen = true;
        bool pinching;
        float pinchDist;

        float ShopVisibleWidth => shopOpen && !portrait ? ShopWidth : 0f;
        float ShopVisibleHeight => shopOpen && portrait ? ShopSheetH : 0f;

        void ShowDecorate()
        {
            SetView(View.Decorate, true);
            var tank = FishTank.Instance;

            var title = Ui.Pill(layer, Ui.Glass, 8, 16).Bd(1, Ui.GlassBorder).Abs(20, 16).Ignore();
            title.Add(new Icon(Icon.Kind.Coral, 20, Ui.Hex("#FF9A6B")));
            Ui.Spacer(title, 8);
            Ui.Text(title, "수조 꾸미기", 16, Ui.Ink, true);

            var hint = (portrait ? Ui.Pill(layer, Ui.A(Ui.Glass, 0.6f), 8, 14).Abs(16, 70) : Ui.Pill(layer, Ui.A(Ui.Glass, 0.6f), 8, 14).Abs(20, float.NaN, float.NaN, 18)).Ignore();
            Ui.Text(hint, "끌어서 옮기기 · 두 손가락으로 크기 조절", 12, Ui.Hex("#D5E6ED"));

            // 상점을 접었을 때 오른쪽 위에 뜨는 버튼 (상점 열기 · 완료)
            shopTab = Ui.Box(layer).Row().Abs(float.NaN, 16, 20);
            var openShop = Ui.Btn(shopTab, () => SetShopOpen(true)).H(44).P(0, 16).R(22).Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            openShop.Add(new Icon(Icon.Kind.Shop, 18, Ui.Ink));
            Ui.Spacer(openShop, 8);
            Ui.Text(openShop, "상점", 15, Ui.Ink, true);
            Ui.Spacer(shopTab, 8);
            var doneTab = Ui.Btn(shopTab, ShowHome).H(44).P(0, 20).R(22).Bg(Ui.Coral);
            Ui.Text(doneTab, "완료", 15, Ui.CoralInk, true);

            // 오른쪽 상점 패널
            VisualElement shop;
            if (portrait)
            {
                // 세로 화면: 아래쪽 시트
                shop = shopPanel = Ui.Box(layer).Abs(0, float.NaN, 0, 0).H(ShopSheetH).Col().Bg(Ui.A(Ui.Panel, 0.95f)).P(12, 14, 10, 14);
                shop.style.borderTopWidth = 1; shop.style.borderTopColor = Ui.Line;
                shop.style.borderTopLeftRadius = shop.style.borderTopRightRadius = 18;
            }
            else
            {
                shop = shopPanel = Ui.Box(layer).Abs(float.NaN, 0, 0, 0).W(ShopWidth).Col().Bg(Ui.A(Ui.Panel, 0.95f)).P(14, 14, 12, 14);
                shop.style.borderLeftWidth = 1; shop.style.borderLeftColor = Ui.Line;
            }
            var head = Ui.Box(shop).Row().NoShrink();
            head.Add(new Icon(Icon.Kind.Shop, 20, Ui.Ink));
            Ui.Spacer(head, 8);
            Ui.Text(head, "상점", 18, Ui.Ink, true).Grow();
            var badge = Ui.Pill(head, Ui.A(Ui.Mint, 0.18f), 4, 10).Bd(1, Ui.A(Ui.Mint, 0.6f)).NoShrink();
            Ui.Text(badge, "테스트 · 무제한", 11, Ui.Mint, true);
            Ui.Spacer(head, 6);
            // 상점 접기 → 오른쪽에 놓인 장식도 고르고 옮길 수 있게
            var fold = Ui.Btn(head, () => SetShopOpen(false)).Size(34, 34).Round().Bg(Ui.Field).NoShrink();
            fold.Add(new Icon(Icon.Kind.Chevron, 16, Ui.Ink));
            Ui.Spacer(shop, 6);
            decorCountLabel = Ui.Text(shop, "", 12, Ui.Sub).NoShrink();
            UpdateDecorCount();
            Ui.Spacer(shop, 8);

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.Grow();
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden; // 손가락으로 끌어 스크롤 (막대가 타일을 가림)
            shop.Add(scroll);
            var catalog = DecorCatalog.Load();
            int cols = portrait ? 3 : 2;
            float tileW = portrait ? (LayerW - 28 - 16) / 3f : (ShopWidth - 28 - 8) / 2f;
            if (catalog.decor.Length == 0)
                Ui.Text(scroll, "장식 목록이 비어 있어요", 13, Ui.Faint);
            VisualElement row = null;
            for (int i = 0; i < catalog.decor.Length; i++)
            {
                var entry = catalog.decor[i];
                if (i % cols == 0) { row = Ui.Box(scroll).Row(Align.FlexStart); row.style.marginBottom = 8; }
                var tile = Ui.Btn(row, () => BuyDecor(entry)).Size(tileW, 118).Col().R(12).Bg(Ui.Field).P(6, 6).NoShrink();
                tile.style.marginRight = i % cols != cols - 1 ? 8 : 0;
                tile.style.justifyContent = Justify.FlexStart;
                var thumb = Ui.Box(tile).H(80).R(9).Bg(Ui.Stage);
                thumb.style.alignSelf = Align.Stretch;
                var tex = Resources.Load<Texture2D>("Decor/" + entry.texture);
                if (tex != null) Ui.Picture(thumb, tex, ScaleMode.ScaleToFit).Abs(4, 4, 4, 2).Ignore();
                Ui.Spacer(tile, 5);
                var name = Ui.Text(tile, entry.nameKo, 12, Ui.Ink, true);
                name.style.unityTextAlign = TextAnchor.MiddleCenter;
                name.pickingMode = PickingMode.Ignore;
            }
            Ui.Spacer(shop, 10);
            var doneRow = Ui.Box(shop).Row().NoShrink();
            var clear = Ui.BigButton(doneRow, "모두 없애기", false, ConfirmClearDecor);
            clear.style.marginRight = 8;
            Ui.BigButton(doneRow, "완료", true, ShowHome);
            SetShopOpen(shopOpen);

            // 고른 장식 위에 뜨는 도구 (뒤집기 · 빼기)
            decorBar = Ui.Box(layer).Row().Abs(0, 0);
            decorBar.style.display = DisplayStyle.None;
            var flip = Ui.Btn(decorBar, () => { if (selectedDecor != null) tank.FlipDecor(selectedDecor); })
                .Size(40, 40).Round().Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            flip.Add(new Icon(Icon.Kind.Flip, 18, Ui.Ink));
            Ui.Spacer(decorBar, 8);
            var trash = Ui.Btn(decorBar, () =>
            {
                if (selectedDecor == null) return;
                var n = selectedDecor.Entry.nameKo;
                tank.RemoveDecor(selectedDecor);
                selectedDecor = null;
                decorBar.style.display = DisplayStyle.None;
                UpdateDecorCount();
                Toast($"{n}{Josa(n, "을", "를")} 뺐어요");
            }).Size(40, 40).Round().Bg(Ui.A(Ui.Amber, 0.9f)).Bd(1, Ui.GlassBorder);
            trash.Add(new Icon(Icon.Kind.Trash, 18, Ui.AmberInk));
            Ui.Spacer(decorBar, 14);
            // 크기 줄이기 · 키우기
            var smaller = Ui.Btn(decorBar, () => ScaleSelected(1f / 1.15f)).Size(40, 40).Round().Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            smaller.Add(new Icon(Icon.Kind.Minus, 16, Ui.Ink));
            Ui.Spacer(decorBar, 8);
            var bigger = Ui.Btn(decorBar, () => ScaleSelected(1.15f)).Size(40, 40).Round().Bg(Ui.Glass).Bd(1, Ui.GlassBorder);
            bigger.Add(new Icon(Icon.Kind.Plus, 16, Ui.Ink));
        }

        void SetShopOpen(bool open)
        {
            shopOpen = open;
            if (shopPanel != null) shopPanel.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            if (shopTab != null) shopTab.style.display = open ? DisplayStyle.None : DisplayStyle.Flex;
            var tank = FishTank.Instance;
            if (tank != null)
            {
                // 세로 화면: 상점 시트 위쪽에 바닥이 보이도록 수조를 올린다
                tank.PortraitTopInset01 = 0.12f;
                tank.PortraitBottomInset01 = open ? (ShopSheetH + 10) / LayerH : 0.06f;
            }
        }

        void ScaleSelected(float factor)
        {
            if (selectedDecor == null || FishTank.Instance == null) return;
            FishTank.Instance.ScaleDecor(selectedDecor, factor);
            float s = selectedDecor.Placed.Scale;
            if (s <= PlacedDecor.MinScale + 0.001f) Toast("가장 작은 크기예요");
            else if (s >= PlacedDecor.MaxScale - 0.001f) Toast("가장 큰 크기예요");
        }

        void ConfirmClearDecor()
        {
            var tank = FishTank.Instance;
            if (tank == null || tank.Decor.Count == 0) { Toast("치울 장식이 없어요"); return; }
            var dim = OpenOverlay();
            dim.Center();
            var card = Ui.Box(dim).W(Mathf.Min(360, LayerW - 32)).Col().R(18).Bg(Ui.Panel).Bd(1, Ui.Line).P(20, 22, 18, 22);
            Ui.Text(card, "장식을 모두 없앨까요?", 18, Ui.Ink, true);
            Ui.Spacer(card, 6);
            Ui.Text(card, $"수조에 놓은 장식 {tank.Decor.Count}개가 모두 사라지고 모래만 남아요.", 13, Ui.Sub).style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(card, 16);
            var row = Ui.Box(card).Row();
            var cancel = Ui.BigButton(row, "취소", false, CloseOverlay);
            cancel.style.marginRight = 8;
            Ui.BigButton(row, "모두 없애기", true, () =>
            {
                CloseOverlay();
                SelectDecor(null);
                dragging = false;
                tank.RemoveAllDecor();
                UpdateDecorCount();
                Toast("장식을 모두 치웠어요");
            });
        }

        void BuyDecor(DecorEntry entry)
        {
            float w = layer.layout.width > 0 ? layer.layout.width : 844;
            float visible = 1f - ShopVisibleWidth / w;
            float hiddenBottom = ShopVisibleHeight / LayerH;
            var item = FishTank.Instance != null ? FishTank.Instance.AddDecor(entry.id, true, visible, hiddenBottom) : null;
            if (item == null) { Toast("장식을 놓지 못했어요"); return; }
            SelectDecor(item);
            UpdateDecorCount();
            Toast($"{entry.nameKo}{Josa(entry.nameKo, "을", "를")} 놓았어요 · 끌어서 옮길 수 있어요");
        }

        void UpdateDecorCount()
        {
            if (decorCountLabel == null) return;
            int n = FishTank.Instance != null ? FishTank.Instance.Decor.Count : 0;
            decorCountLabel.text = n == 0 ? "아직 모래뿐이에요. 마음에 드는 장식을 골라보세요" : $"수조에 놓은 장식 {n}개";
            decorCountLabel.style.whiteSpace = WhiteSpace.Normal;
        }

        void SelectDecor(DecorItem item)
        {
            if (selectedDecor != null && selectedDecor != item) selectedDecor.SetHighlight(false);
            selectedDecor = item;
            if (item != null) item.SetHighlight(true);
            if (decorBar != null) decorBar.style.display = item != null ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>꾸미기 화면: 장식 누르기 → 고르기, 끌기 → 바닥 위에서 옮기기.</summary>
        void UpdateDecorate()
        {
            var tank = FishTank.Instance;
            if (tank == null) return;
            Vector2 sp = Input.mousePosition;

            // 두 손가락 핀치 → 고른 장식 크기 조절 (PC는 마우스 휠)
            if (Input.touchCount >= 2)
            {
                float dist = Vector2.Distance(Input.GetTouch(0).position, Input.GetTouch(1).position);
                if (!pinching)
                {
                    pinching = true;
                    dragging = false;
                    pinchDist = dist;
                    if (selectedDecor == null)
                    {
                        var mid = (Input.GetTouch(0).position + Input.GetTouch(1).position) * 0.5f;
                        SelectDecor(tank.PickDecorAt(mid));
                    }
                }
                else if (selectedDecor != null && pinchDist > 1f && dist > 1f)
                {
                    tank.ScaleDecor(selectedDecor, dist / pinchDist, commit: false);
                    pinchDist = dist;
                }
                PlaceDecorBar();
                return;
            }
            if (pinching)
            {
                // 손가락을 모두 뗄 때까지 끌기를 막는다 (한 손가락이 남아 있으면 장식이 튄다)
                if (Input.touchCount == 0) { pinching = false; tank.CommitDecor(); }
                PlaceDecorBar();
                return;
            }
            float wheel = Input.mouseScrollDelta.y;
            if (selectedDecor != null && Mathf.Abs(wheel) > 0.01f)
                tank.ScaleDecor(selectedDecor, Mathf.Pow(1.08f, wheel));

            if (Input.GetMouseButtonDown(0))
            {
                var pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y));
                var picked = root.panel.Pick(pp);
                bool onTank = picked == null || picked == root || picked == root.parent || picked == root.panel.visualTree;
                if (onTank)
                {
                    var d = tank.PickDecorAt(sp);
                    SelectDecor(d);
                    if (d != null)
                    {
                        dragging = true;
                        grabOffset = sp - (Vector2)tank.WorldToScreen(d.transform.position);
                    }
                    else if (tank.IsPortrait) { decorPanning = true; lastPanX = sp.x; } // 빈 곳을 끌면 수조 둘러보기
                }
            }
            if (dragging && selectedDecor != null && Input.GetMouseButton(0))
            {
                if (tank.FloorPointFromScreen(sp - grabOffset, out var p)) tank.MoveDecor(selectedDecor, p.x, p.z);
            }
            if (decorPanning)
            {
                if (Input.GetMouseButton(0)) { tank.PanByPixels(sp.x - lastPanX); lastPanX = sp.x; }
                else decorPanning = false;
            }
            if (dragging && Input.GetMouseButtonUp(0))
            {
                dragging = false;
                tank.CommitDecor();
            }
            PlaceDecorBar();
        }

        void PlaceDecorBar()
        {
            if (decorBar == null || selectedDecor == null || root.panel == null) return;
            var top = selectedDecor.transform.position + Vector3.up * selectedDecor.WorldHeight;
            Vector3 s = FishTank.Instance.WorldToScreen(top);
            var pp = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(s.x, Screen.height - s.y));
            float w = layer.layout.width > 0 ? layer.layout.width : 844;
            float x = Mathf.Clamp(pp.x - layer.layout.x - 104, 8, w - ShopVisibleWidth - 230);
            float y = Mathf.Clamp(pp.y - layer.layout.y - 50, 64, LayerH - ShopVisibleHeight - 56);
            decorBar.style.left = x;
            decorBar.style.top = y;
        }

        /// <summary>받침 있는 글자면 a(을/이), 없으면 b(를/가).</summary>
        static string Josa(string word, string a, string b)
        {
            if (string.IsNullOrEmpty(word)) return b;
            char c = word[word.Length - 1];
            return c >= 0xAC00 && c <= 0xD7A3 && (c - 0xAC00) % 28 != 0 ? a : b;
        }

        // ================= 2. 촬영 =================

        Image preview;
        bool previewDirty;

        void OpenCamera()
        {
            SetView(View.Camera, false);
            backdrop.Bg(Ui.CamBlack);

            var stage = previewStage = portrait ? Ui.Box(layer).Abs(0, 0, 0, 150) : Ui.Box(layer).Abs(0, 0, 120, 0);
            stage.style.overflow = Overflow.Hidden;
            preview = Ui.Picture(stage, null, ScaleMode.ScaleAndCrop);
            preview.Fill();

            // 가이드 틀 바깥을 어둡게
            var frame = new GuideFrame();
            float fx = portrait ? 0.05f : 0.12f, fy = portrait ? 0.3f : 0.2f; // 물고기는 옆으로 길어서 세로 화면에선 가로로 넓은 틀
            var dimTop = Ui.Box(stage).Abs(0, 0, 0).Bg(Ui.A(Color.black, 0.35f)).Ignore();
            dimTop.style.height = Pct(fy * 100);
            var dimBottom = Ui.Box(stage).Abs(0, float.NaN, 0, 0).Bg(Ui.A(Color.black, 0.35f)).Ignore();
            dimBottom.style.height = Pct(fy * 100 - 4);
            var dimLeft = Ui.Box(stage).Abs(0).Bg(Ui.A(Color.black, 0.35f)).Ignore();
            dimLeft.style.top = Pct(fy * 100); dimLeft.style.bottom = Pct(fy * 100 - 4); dimLeft.style.width = Pct(fx * 100);
            var dimRight = Ui.Box(stage).Abs(float.NaN, float.NaN, 0).Bg(Ui.A(Color.black, 0.35f)).Ignore();
            dimRight.style.top = Pct(fy * 100); dimRight.style.bottom = Pct(fy * 100 - 4); dimRight.style.width = Pct(fx * 100);
            stage.Add(frame);
            frame.Abs();
            frame.style.left = Pct(fx * 100); frame.style.right = Pct(fx * 100);
            frame.style.top = Pct(fy * 100); frame.style.bottom = Pct(fy * 100 - 4);

            var close = Ui.Btn(stage, ShowMain).Abs(16, 14).Size(44, 44).Round().Bg(Ui.A(Color.black, 0.55f));
            close.Add(new Icon(Icon.Kind.Close, 20, Color.white));

            var tipRow = Ui.Box(stage).Abs(portrait ? 68 : 0, portrait ? 18 : 18, portrait ? 16 : 0).Row().Ignore();
            tipRow.style.justifyContent = portrait ? Justify.FlexStart : Justify.Center;
            var tip = Ui.Pill(tipRow, Ui.A(Color.black, 0.62f), 8, 16);
            tip.style.flexShrink = 1;
            var tipText = Ui.Text(tip, "물고기 전체가 틀 안에 들어오게, 옆에서 찍어주세요", 14, Ui.Ink);
            tipText.style.whiteSpace = WhiteSpace.Normal;
            tipText.style.flexShrink = 1;

            var chips = portrait ? Ui.Box(stage).Abs(16, float.NaN, float.NaN, 16).Col().Ignore() : Ui.Box(stage).Abs(92, float.NaN, float.NaN, 16).Row().Ignore();
            chips.style.alignItems = Align.FlexStart;
            Chip(chips, Icon.Kind.Frame, "머리와 꼬리 모두 보이게");
            Ui.Spacer(chips, 8);
            Chip(chips, Icon.Kind.Hand, "손에 들고 찍어도 괜찮아요");

            // 조작부 (가로: 오른쪽 세로 막대, 세로: 아래쪽 가로 막대)
            var side = portrait ? Ui.Box(layer).Abs(0, float.NaN, 0, 0).H(150).Bg(Ui.CamBlack).Row().Center()
                                : Ui.Box(layer).Abs(float.NaN, 0, 0, 0).W(120).Bg(Ui.CamBlack).Col().Center();
            VisualElement albumBox = null;
            if (portrait) { albumBox = Ui.Box(side).Col().Center().W(80); Ui.Spacer(side, 36); }
            var shutter = Ui.Btn(side, Shoot).Size(76, 76).Round().Bg(Ui.Coral).Bd(5, Color.white);
            shutter.name = "shutter";
            if (portrait) Ui.Spacer(side, 116); else Ui.Spacer(side, 32);
            var albumParent = portrait ? albumBox : side;
            var album = Ui.Btn(albumParent, PickFromAlbum).Size(48, 48).R(12).Bg(Ui.Hex("#22313A")).Bd(2, Ui.A(Color.white, 0.7f));
            album.Add(new Icon(Icon.Kind.Album, 22, Ui.Ink));
            Ui.Spacer(albumParent, 6);
            Ui.Text(albumParent, "앨범", 11, Ui.Hex("#B9C6CD"));

            StartCamera();
        }

        static Length Pct(float v) => new(v, LengthUnit.Percent);

        static void Chip(VisualElement parent, Icon.Kind icon, string text)
        {
            var c = Ui.Pill(parent, Ui.A(Color.black, 0.62f), 6, 12);
            c.Add(new Icon(icon, 14, Ui.Ink));
            Ui.Spacer(c, 6);
            Ui.Text(c, text, 12, Ui.Ink);
        }

        void StartCamera()
        {
            if (testImage != null && (WebCamTexture.devices.Length == 0 || !Application.isMobilePlatform))
            {
                preview.image = testImage;
                return;
            }
            if (webcam != null) // 화면을 돌려 다시 그릴 때는 켜져 있는 카메라를 그대로 쓴다
            {
                preview.image = webcam;
                previewDirty = true;
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                var cb = new PermissionCallbacks();
                cb.PermissionGranted += _ => { if (view == View.Camera) StartCamera(); };
                cb.PermissionDenied += _ => Toast("카메라 권한이 없어요 · 앨범에서 골라주세요");
                cb.PermissionDeniedAndDontAskAgain += _ => Toast("설정에서 카메라 권한을 켜주세요 · 지금은 앨범을 쓸 수 있어요");
                Permission.RequestUserPermission(Permission.Camera, cb);
                return;
            }
#endif
            var devices = WebCamTexture.devices;
            if (devices.Length == 0) { Toast("카메라를 찾지 못했어요 · 앨범에서 골라주세요"); return; }
            string name = devices[0].name;
            foreach (var d in devices) if (!d.isFrontFacing) { name = d.name; break; }
            webcam = new WebCamTexture(name, 1920, 1080, 30);
            webcam.Play();
            preview.image = webcam;
            previewDirty = true;
        }

        void ApplyPreviewRotation()
        {
            if (webcam == null || preview == null) return;
            int angle = webcam.videoRotationAngle;
            preview.style.rotate = new Rotate(angle); // 시계 방향 보정 각
            // 90°/270° 이면 요소 자체를 가로·세로 바꾼 크기로 두고 돌려야 화면을 꽉 채운다
            var sz = previewStage != null ? previewStage.layout.size : Vector2.zero;
            if (((angle % 180) + 180) % 180 == 90 && sz.x > 0 && sz.y > 0)
            {
                preview.style.right = StyleKeyword.Auto; preview.style.bottom = StyleKeyword.Auto;
                preview.style.width = sz.y; preview.style.height = sz.x;
                preview.style.left = (sz.x - sz.y) * 0.5f; preview.style.top = (sz.y - sz.x) * 0.5f;
            }
            else
            {
                preview.style.width = StyleKeyword.Auto; preview.style.height = StyleKeyword.Auto;
                preview.style.left = 0; preview.style.top = 0; preview.style.right = 0; preview.style.bottom = 0;
            }
            preview.style.scale = new Scale(new Vector2(1, webcam.videoVerticallyMirrored ? -1 : 1));
        }

        void StopCamera()
        {
            if (webcam != null) { webcam.Stop(); Destroy(webcam); webcam = null; }
        }

        void Shoot()
        {
            Texture2D tex;
            if (webcam != null && webcam.isPlaying && webcam.width > 100)
            {
                tex = new Texture2D(webcam.width, webcam.height, TextureFormat.RGBA32, false);
                tex.SetPixels32(webcam.GetPixels32());
                tex.Apply();
                tex = RotateTexture(tex, webcam.videoRotationAngle);
            }
            else if (testImage != null) tex = testImage;
            else { Toast("카메라가 아직 준비되지 않았어요"); return; }
            Submit(tex);
        }

        static Texture2D RotateTexture(Texture2D src, int angle)
        {
            angle = ((angle % 360) + 360) % 360;
            if (angle == 0) return src;
            int w = src.width, h = src.height;
            var s = src.GetPixels32();
            bool swap = angle == 90 || angle == 270;
            var dst = new Texture2D(swap ? h : w, swap ? w : h, TextureFormat.RGBA32, false);
            var d = new Color32[s.Length];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var c = s[y * w + x];
                    switch (angle)
                    {
                        case 90: d[(w - 1 - x) * h + y] = c; break;           // 시계 방향 90°
                        case 180: d[(h - 1 - y) * w + (w - 1 - x)] = c; break;
                        case 270: d[x * h + (h - 1 - y)] = c; break;
                    }
                }
            dst.SetPixels32(d);
            dst.Apply();
            Destroy(src);
            return dst;
        }

        void PickFromAlbum()
        {
#if UNITY_EDITOR || UNITY_ANDROID || UNITY_IOS
            NativeGallery.GetImageFromGallery(path =>
            {
                if (string.IsNullOrEmpty(path)) return;
                var tex = NativeGallery.LoadImageAtPath(path, 2048, false);
                if (tex == null) { Toast("사진을 열지 못했어요"); return; }
                Submit(tex);
            }, "잡은 물고기 사진 고르기", "image/*");
#else
            if (testImage != null) Submit(testImage);
            else Toast("PC 버전에서는 앨범을 쓸 수 없어요 (-testImage 사용)");
#endif
        }

        void Submit(Texture2D tex)
        {
            photo = tex;
            photoJpg = tex.EncodeToJPG(90);
            if (processing != null) StopCoroutine(processing);
            processing = StartCoroutine(Process());
        }

        /// <summary>사진 | 패널 두 칸 화면. 가로는 좌우, 세로는 위아래로 나눈다.</summary>
        VisualElement SplitRow()
        {
            var row = Ui.Box(layer).Fill();
            return portrait ? row.Col() : row.Row(Align.Stretch);
        }

        VisualElement SplitFirst(VisualElement row, float landscapePct, float portraitPct)
        {
            var e = Ui.Box(row).NoShrink();
            if (portrait) e.style.height = Pct(portraitPct); else e.WPct(landscapePct);
            return e;
        }

        // ================= 3. 처리 중 =================

        class Step { public VisualElement dot; public Label title, note; public int state; }
        readonly Step[] steps = new Step[3];
        VisualElement progressFill;

        void ShowProcessing()
        {
            SetView(View.Processing, false);
            var row = SplitRow();

            var left = SplitFirst(row, 59.7f, 42f);
            left.style.overflow = Overflow.Hidden;
            var img = Ui.Picture(left, photo, ScaleMode.ScaleAndCrop).Fill();
            img.tintColor = new Color(0.45f, 0.45f, 0.45f);
            var scan = Ui.Box(left).Abs(0, 0, float.NaN, 0).W(3).Bg(Ui.Mint).Ignore();
            var glow = Ui.Box(left).Abs(0, 0, float.NaN, 0).W(24).Bg(Ui.A(Ui.Mint, 0.18f)).Ignore();
            float t0 = Time.time;
            scan.schedule.Execute(() =>
            {
                float w = left.layout.width;
                float u = Mathf.PingPong((Time.time - t0) * 0.7f, 1f);
                scan.style.left = u * w;
                glow.style.left = u * w - 10;
            }).Every(16);

            var right = portrait ? Ui.Box(row).Grow().Col().Bg(Ui.Panel).P(26, 24, 24, 24) : Ui.Box(row).Grow().Col().Bg(Ui.Panel).P(36, 32, 30, 32);
            Ui.Text(right, "물고기를 살펴보는 중", 22, Ui.Ink, true);
            Ui.Spacer(right, 6);
            Ui.Text(right, "보통 2~3초 걸려요", 13, Ui.Sub);
            Ui.Spacer(right, 22);

            string[] names = { "사진 보내기", "어종 확인 · 영역 분리", "헤엄칠 준비" };
            for (int i = 0; i < 3; i++)
            {
                var li = Ui.Box(right).Row();
                var dot = Ui.Box(li).Size(28, 28).Round().Center().NoShrink();
                Ui.Spacer(li, 12);
                var title = Ui.Text(li, names[i], 15, Ui.Faint);
                var note = Ui.Text(li, "", 13, Ui.Sub);
                note.style.marginLeft = StyleKeyword.Auto;
                steps[i] = new Step { dot = dot, title = title, note = note };
                SetStep(i, 0);
                if (i < 2) Ui.Spacer(right, 14);
            }

            var track = Ui.Box(right).H(6).Round().Bg(Ui.Track);
            track.style.marginTop = StyleKeyword.Auto;
            track.style.overflow = Overflow.Hidden;
            progressFill = Ui.Box(track).H(6).Round().Bg(Ui.Mint);
            progressFill.style.width = Pct(4);
        }

        /// <param name="state">0 대기, 1 진행 중, 2 완료</param>
        void SetStep(int i, int state, string note = null)
        {
            var s = steps[i];
            if (s == null) return;
            stepState[i] = state;
            if (note != null) stepNote[i] = note;
            s.state = state;
            s.dot.Clear();
            s.dot.Bd(0, Color.clear).Bg(Color.clear);
            s.dot.style.rotate = new Rotate(0);
            s.title.SetBold(state == 1);
            s.title.style.color = state == 0 ? Ui.Faint : Ui.Ink;
            if (state == 2)
            {
                s.dot.Bg(Ui.Mint);
                s.dot.Add(new Icon(Icon.Kind.Check, 16, Ui.Deep, 3f));
            }
            else if (state == 1)
            {
                s.dot.Bd(3, Ui.Mint);
                s.dot.style.borderRightColor = Ui.A(Ui.Mint, 0.2f);
                var dot = s.dot;
                dot.schedule.Execute(() => { if (s.state == 1) dot.style.rotate = new Rotate(Time.time * 360f % 360f); })
                   .Every(16).Until(() => s.state != 1);
            }
            else s.dot.Bd(2, Ui.Line);
            if (note != null)
            {
                s.note.text = note;
                s.note.style.color = state == 2 ? Ui.Mint : Ui.Sub;
            }
        }

        void SetProgress(float u) { progressValue = u; if (progressFill != null) progressFill.style.width = Pct(Mathf.Clamp01(u) * 100f); }

        IEnumerator Process()
        {
            ShowProcessing();
            float t0 = Time.time;
            SetStep(0, 1, "0%");
            CatchResult res = null;
            string err = null;
            bool uploaded = false;
            float serverStart = 0;

            var upload = StartCoroutine(SonMatApi.UploadCatch(photoJpg, r => res = r, e => err = e, p =>
            {
                if (uploaded) return;
                SetStep(0, 1, $"{Mathf.RoundToInt(p * 100)}%");
                SetProgress(p * 0.4f);
                if (p >= 1f)
                {
                    uploaded = true;
                    serverStart = Time.time;
                    SetStep(0, 2, "완료");
                    SetStep(1, 1, "손·배경 지우는 중");
                }
            }));
            while (res == null && err == null)
            {
                if (uploaded) SetProgress(0.4f + 0.4f * (1f - Mathf.Exp(-(Time.time - serverStart) * 1.2f)));
                yield return null;
            }
            if (err != null) { ShowError(err); yield break; }

            if (!uploaded) SetStep(0, 2, "완료");
            var top = res.species != null && res.species.Length > 0 ? res.species[0] : null;
            SetStep(1, 2, top != null ? top.name_ko : "완료");
            SetProgress(0.85f);
            yield return new WaitForSeconds(0.35f);

            if (!res.Ok)
            {
                result = res;
                ShowRetake(res);
                yield break;
            }

            SetStep(2, 1, "색 맞추는 중");
            Texture2D tex = null;
            yield return SonMatApi.DownloadCutout(res.cutout_url, t => tex = t, e => err = e);
            if (err != null) { ShowError(err); yield break; }
            SetStep(2, 2, "완료");
            SetProgress(1f);
            // 너무 빨리 지나가면 무슨 일이 있었는지 안 보여서 최소 1.6초는 보여 준다
            float wait = 1.6f - (Time.time - t0);
            yield return new WaitForSeconds(Mathf.Max(wait, 0.3f));

            result = res;
            cutout = tex;
            chosenSpecies = top != null ? top.key : AllSpecies[0];
            chosenManually = false;
            lengthTouched = false;
            lengthCm = res.default_length_cm > 0 ? res.default_length_cm : DefaultLength[chosenSpecies];
            ShowResult();
        }

        // ================= 4. 결과 확인 =================

        Label speciesLabel, probLabel;
        VisualElement chipRow;
        TextField lengthField;
        bool showAllSpecies;

        void ShowResult()
        {
            SetView(View.Result, false);
            showAllSpecies = false;
            var row = SplitRow();

            var left = SplitFirst(row, 52.6f, 40f).Bg(Ui.Stage);
            left.style.overflow = Overflow.Hidden;
            Ui.Box(left).Abs(0, float.NaN, 0, 0).H(90).Bg(Ui.StageFloor).Ignore();
            var fishImg = Ui.Picture(left, cutout, ScaleMode.ScaleToFit).Abs(28, 64, 28, 44);
            var back = Ui.Btn(left, OpenCamera).Abs(16, 14).Size(44, 44).Round().Bg(Ui.A(Color.black, 0.4f));
            back.Add(new Icon(Icon.Kind.Back, 20, Color.white));
            Ui.Text(left, "수조에서는 이 모습으로 헤엄쳐요", 12, Ui.Soft).Abs(16, float.NaN, float.NaN, 14);

            var right = Ui.Box(row).Grow().Col().Bg(Ui.Panel).P(22, 28, 20, 28);
            Ui.Text(right, "이 물고기는", 13, Ui.Sub);
            Ui.Spacer(right, 4);
            var nameRow = Ui.Box(right).Row(Align.FlexEnd);
            speciesLabel = Ui.Text(nameRow, "", 26, Ui.Ink, true);
            Ui.Spacer(nameRow, 10);
            probLabel = Ui.Text(nameRow, "", 14, Ui.Mint, true);
            probLabel.style.marginBottom = 5;

            Ui.Spacer(right, 14);
            Ui.Text(right, "다른 물고기라면 골라주세요", 12, Ui.Sub);
            Ui.Spacer(right, 8);
            chipRow = Ui.Box(right).Row();
            chipRow.style.flexWrap = Wrap.Wrap;

            Ui.Spacer(right, 6);
            var lenRow = Ui.Box(right).Row();
            Ui.Text(lenRow, "길이", 13, Ui.Sub).W(34);
            var stepper = Ui.Box(lenRow).Row().H(40).R(10).Bg(Ui.Field).Bd(1, Ui.Line).P(0, 4);
            var minus = Ui.Btn(stepper, () => NudgeLength(-1)).Size(32, 32).R(8);
            minus.Add(new Icon(Icon.Kind.Minus, 16, Ui.Ink));
            lengthField = Ui.TextInput(stepper, lengthCm.ToString("0"));
            lengthField.W(52);
            lengthField.keyboardType = TouchScreenKeyboardType.NumberPad;
            var input = lengthField.Q(className: TextField.inputUssClassName);
            if (input != null)
            {
                input.Bd(0, Color.clear).Bg(Color.clear).P(0, 4);
                input.style.fontSize = 17;
                input.style.unityFontDefinition = new StyleFontDefinition(FontDefinition.FromFont(Resources.Load<Font>("Fonts/NotoSansKR-Bold")));
                input.style.unityTextAlign = TextAnchor.MiddleCenter;
                input.style.minHeight = 32;
            }
            lengthField.RegisterValueChangedCallback(e =>
            {
                if (float.TryParse(e.newValue, out var v) && v > 0 && v < 300) { lengthCm = v; lengthTouched = true; }
            });
            Ui.Text(stepper, "cm", 13, Ui.Sub);
            var plus = Ui.Btn(stepper, () => NudgeLength(1)).Size(32, 32).R(8);
            plus.Add(new Icon(Icon.Kind.Plus, 16, Ui.Ink));
            Ui.Spacer(lenRow, 10);
            var lenHint = Ui.Text(lenRow, "평균 크기 · 고쳐주세요", 12, Ui.Faint);
            lenHint.style.flexShrink = 1;
            lenHint.style.whiteSpace = WhiteSpace.Normal;

            var buttons = Ui.Box(right).Row();
            buttons.style.marginTop = StyleKeyword.Auto;
            Ui.BigButton(buttons, "다시 찍기", false, OpenCamera);
            Ui.Spacer(buttons, 10);
            var add = Ui.BigButton(buttons, "수조에 넣기", true, AddToTank);
            add.name = "addToTank";

            RefreshSpecies();
        }

        void NudgeLength(int d)
        {
            lengthCm = Mathf.Clamp(Mathf.Round(lengthCm) + d, 5, 200);
            lengthTouched = true;
            lengthField.SetValueWithoutNotify(lengthCm.ToString("0"));
        }

        float ProbOf(string key)
        {
            if (result?.species == null) return -1;
            foreach (var s in result.species) if (s.key == key) return s.prob;
            return -1;
        }

        void ChooseSpecies(string key, bool manual)
        {
            chosenSpecies = key;
            chosenManually = manual;
            if (!lengthTouched)
            {
                lengthCm = DefaultLength[key];
                lengthField?.SetValueWithoutNotify(lengthCm.ToString("0"));
            }
            RefreshSpecies();
        }

        void RefreshSpecies()
        {
            speciesLabel.text = FishInfo.NameKo(chosenSpecies);
            float p = ProbOf(chosenSpecies);
            if (chosenManually) { probLabel.text = "직접 골랐어요"; probLabel.style.color = Ui.Sub; }
            else if (p >= 0.6f) { probLabel.text = $"{Mathf.RoundToInt(p * 100)}% 확실"; probLabel.style.color = Ui.Mint; }
            else { probLabel.text = $"{Mathf.RoundToInt(p * 100)}% · 맞는지 봐주세요"; probLabel.style.color = Ui.Amber; }

            chipRow.Clear();
            var keys = new List<string>();
            if (showAllSpecies) keys.AddRange(AllSpecies);
            else if (result?.species != null) foreach (var s in result.species) keys.Add(s.key);
            if (!keys.Contains(chosenSpecies)) keys.Insert(0, chosenSpecies);

            foreach (var key in keys)
            {
                bool selected = key == chosenSpecies;
                string text = FishInfo.NameKo(key) + (selected && !chosenManually ? " 맞아요" : "");
                var chip = SpeciesChip(text, selected, () => ChooseSpecies(key, key != result?.species?[0].key));
                chipRow.Add(chip);
            }
            if (!showAllSpecies)
                chipRow.Add(SpeciesChip("직접 고르기", false, () => { showAllSpecies = true; RefreshSpecies(); }));
        }

        static VisualElement SpeciesChip(string text, bool selected, Action onClick)
        {
            var b = Ui.Btn(null, onClick).H(36).Round().P(0, 14);
            b.style.marginRight = 8; b.style.marginBottom = 8;
            if (selected) { b.Bd(2, Ui.Mint).Bg(Ui.A(Ui.Mint, 0.16f)); Ui.Text(b, text, 13, Ui.Ink, true); }
            else { b.Bd(1, Ui.Line); Ui.Text(b, text, 13, Ui.Hex("#DCE9EF")); }
            return b;
        }

        void AddToTank()
        {
            if (cutout == null || result == null) return;
            var record = new CatchRecord
            {
                id = result.id,
                species = chosenSpecies,
                nameKo = FishInfo.NameKo(chosenSpecies),
                archetype = Archetypes[chosenSpecies],
                lengthCm = lengthCm,
                aspect = result.aspect > 0 ? result.aspect : (float)cutout.width / cutout.height,
                caughtAt = DateTime.Now.ToString("s"),
            };
            try { CatchStore.Save(record, cutout); }
            catch (Exception e) { Debug.LogWarning("[SonMat] 저장 실패: " + e.Message); }
            catchThumbs[record.id] = cutout;
            FishTank.Instance?.AddCaughtFish(record.id, cutout, record.species, record.archetype, record.lengthCm, record.aspect, record.DateText());
            ShowHome();
            Toast($"{record.nameKo}{(HasBatchim(record.nameKo) ? "이" : "가")} 수조에 들어갔어요");
        }

        static bool HasBatchim(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            char c = word[^1];
            return c >= 0xAC00 && c <= 0xD7A3 && (c - 0xAC00) % 28 != 0;
        }

        // ================= 5. 다시 찍기 / 오류 =================

        void ShowRetake(CatchResult res)
        {
            SetView(View.Retake, false);
            lastErrorMessage = null;
            var row = SplitRow();

            var left = SplitFirst(row, 52.6f, 42f).Bg(Color.black);
            left.style.overflow = Overflow.Hidden;
            var img = Ui.Picture(left, photo, ScaleMode.ScaleToFit).Fill();
            img.tintColor = new Color(0.7f, 0.7f, 0.7f);
            var marks = Ui.Box(left).Fill().Ignore();
            left.RegisterCallback<GeometryChangedEvent>(_ => DrawRetakeMarks(marks, left.layout.size, res));

            var right = RetakePanel(row, res.title ?? "다시 찍어주세요", res.message ?? "");
            var tipBox = Ui.Box(right).Row().R(12).Bg(Ui.Field).P(12, 12);
            tipBox.Add(new Icon(Icon.Kind.Fish, 34, Ui.Mint, 1.6f));
            Ui.Spacer(tipBox, 10);
            var tipText = Ui.Box(tipBox).Col();
            Ui.Text(tipText, "이렇게 찍으면 좋아요", 13, Ui.Ink, true);
            Ui.Spacer(tipText, 2);
            Ui.Text(tipText, "옆모습 · 틀 안에 전체 · 바닥이나 손 위 모두 OK", 12, Ui.Sub);

            var buttons = Ui.Box(right).Row();
            buttons.style.marginTop = StyleKeyword.Auto;
            Ui.BigButton(buttons, "앨범에서 고르기", false, PickFromAlbum);
            Ui.Spacer(buttons, 10);
            Ui.BigButton(buttons, "다시 찍기", true, OpenCamera);
        }

        VisualElement RetakePanel(VisualElement row, string title, string message)
        {
            var right = Ui.Box(row).Grow().Col().Bg(Ui.Panel).P(30, 28, 20, 28);
            var head = Ui.Box(right).Row();
            var badge = Ui.Box(head).Size(36, 36).Round().Bg(Ui.A(Ui.Amber, 0.18f)).Center();
            badge.Add(new Icon(Icon.Kind.Warn, 20, Ui.Amber));
            Ui.Spacer(head, 10);
            var t = Ui.Text(head, title, 22, Ui.Ink, true);
            t.style.flexShrink = 1; t.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(right, 14);
            var msg = Ui.Text(right, message, 14, Ui.Soft);
            msg.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(right, 14);
            return right;
        }

        void DrawRetakeMarks(VisualElement marks, Vector2 area, CatchResult res)
        {
            marks.Clear();
            if (photo == null || area.x <= 0) return;
            // ScaleToFit 로 그려진 사진 영역
            float ar = (float)photo.width / photo.height;
            float w = area.x, h = w / ar;
            if (h > area.y) { h = area.y; w = h * ar; }
            float ox = (area.x - w) * 0.5f, oy = (area.y - h) * 0.5f;
            Color band = Ui.A(Ui.Amber, 0.25f);
            const float t = 34;

            void Tag(string text, float x, float y)
            {
                var tag = Ui.Box(marks).Abs(Mathf.Clamp(x, 8, area.x - 150), Mathf.Clamp(y, 8, area.y - 36)).R(8).Bg(Ui.Amber).P(6, 10);
                Ui.Text(tag, text, 12, Ui.AmberInk, true);
            }

            if (res.reason_code == "edge_cut" && res.edges != null && res.edges.Length > 0)
            {
                foreach (var e in res.edges)
                {
                    var b = Ui.Box(marks).Bg(band);
                    switch (e)
                    {
                        case "left": b.Abs(ox, oy).Size(t, h); b.style.borderRightWidth = 3; break;
                        case "right": b.Abs(ox + w - t, oy).Size(t, h); b.style.borderLeftWidth = 3; break;
                        case "top": b.Abs(ox, oy).Size(w, t); b.style.borderBottomWidth = 3; break;
                        case "bottom": b.Abs(ox, oy + h - t).Size(w, t); b.style.borderTopWidth = 3; break;
                    }
                    b.style.borderLeftColor = b.style.borderRightColor = b.style.borderTopColor = b.style.borderBottomColor = Ui.Amber;
                }
                string first = res.edges[0];
                float tx = first == "right" ? ox + w - t - 140 : ox + t + 8;
                float ty = first == "bottom" ? oy + h - t - 36 : oy + t + 8;
                Tag("여기서 잘렸어요", tx, ty);
            }
            else if (res.box != null && res.box.Length == 4)
            {
                float x0 = ox + res.box[0] * w, y0 = oy + res.box[1] * h;
                float bw = (res.box[2] - res.box[0]) * w, bh = (res.box[3] - res.box[1]) * h;
                Ui.Box(marks).Abs(x0, y0).Size(bw, bh).Bd(3, Ui.Amber).R(10);
                string label = res.reason_code switch
                {
                    "tail_missing" => "꼬리를 확인해주세요",
                    "too_small" => "물고기가 너무 작아요",
                    _ => "물고기 모양이 흐려요",
                };
                Tag(label, x0, y0 + bh + 6 > area.y - 36 ? y0 - 34 : y0 + bh + 6);
            }
        }

        void ShowError(string message)
        {
            SetView(View.Retake, false);
            lastErrorMessage = message;
            var row = SplitRow();
            var left = SplitFirst(row, 52.6f, 36f).Bg(Color.black);
            left.style.overflow = Overflow.Hidden;
            if (photo != null) Ui.Picture(left, photo, ScaleMode.ScaleAndCrop).Fill().tintColor = new Color(0.5f, 0.5f, 0.5f);

            var right = RetakePanel(row, "서버에 연결하지 못했어요", message);
            var help = Ui.Text(right, "PC에서 추론 서버와 터널이 켜져 있는지, 서버 설정의 주소가 맞는지 확인해주세요.", 12, Ui.Sub);
            help.style.whiteSpace = WhiteSpace.Normal;

            var buttons = Ui.Box(right).Row();
            buttons.style.marginTop = StyleKeyword.Auto;
            Ui.BigButton(buttons, "서버 설정", false, OpenSettings);
            Ui.Spacer(buttons, 10);
            Ui.BigButton(buttons, "다시 시도", true, () => { if (photo != null) Submit(photo); });
        }

        // ================= 목록 · 설정 (오버레이) =================

        void CloseOverlay()
        {
            overlay.Clear();
            overlay.pickingMode = PickingMode.Ignore;
        }

        VisualElement OpenOverlay()
        {
            CloseOverlay();
            HideInfo();
            var dim = Ui.Box(overlay).Fill().Bg(Ui.A(Color.black, 0.45f));
            dim.RegisterCallback<PointerDownEvent>(e => { if (e.target == dim) CloseOverlay(); });
            return dim;
        }

        void OpenList()
        {
            var dim = OpenOverlay();
            var drawer = Ui.Box(dim).Abs(float.NaN, 0, 0, 0).W(320).Col().Bg(Ui.Panel).P(18, 18, 14, 18);
            drawer.style.borderLeftWidth = 1; drawer.style.borderLeftColor = Ui.Line;

            var head = Ui.Box(drawer).Row();
            Ui.Text(head, "내 수조", 20, Ui.Ink, true).Grow();
            var close = Ui.Btn(head, CloseOverlay).Size(36, 36).Round().Bg(Ui.Field);
            close.Add(new Icon(Icon.Kind.Close, 16, Ui.Ink));
            Ui.Spacer(drawer, 10);

            var tank = FishTank.Instance;
            var mine = new List<FishInfo>();
            int builtIn = 0;
            if (tank != null) foreach (var f in tank.Fishes) { if (f == null) continue; if (f.caughtByUser) mine.Add(f); else builtIn++; }

            Ui.Text(drawer, $"내가 잡은 물고기 {mine.Count}마리", 13, Ui.Sub);
            if (mine.Count > 0)
            {
                Ui.Spacer(drawer, 2);
                Ui.Text(drawer, "누르면 그 물고기를 따라가며 보여줘요", 12, Ui.Faint);
            }
            Ui.Spacer(drawer, 8);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.Grow();
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            drawer.Add(scroll);
            if (mine.Count == 0)
            {
                var empty = Ui.Text(scroll, "아직 없어요. 잡은 물고기를 찍어서 수조에 넣어보세요!", 13, Ui.Faint);
                empty.style.whiteSpace = WhiteSpace.Normal;
            }
            for (int i = mine.Count - 1; i >= 0; i--)
            {
                var f = mine[i];
                bool now = tank.FocusedFish == f;
                var item = Ui.Btn(scroll, () => { CloseOverlay(); StartFollow(f); }).Row().R(12).Bg(Ui.Field).P(8, 10);
                if (now) item.Bd(1, Ui.A(Ui.Hex("#FFE7A8"), 0.7f));
                item.style.marginBottom = 8;
                var thumbBox = Ui.Box(item).Size(72, 40).R(8).Bg(Ui.Stage).NoShrink();
                if (f.catchId != null && catchThumbs.TryGetValue(f.catchId, out var tex))
                    Ui.Picture(thumbBox, tex, ScaleMode.ScaleToFit).Abs(4, 2, 4, 2);
                Ui.Spacer(item, 12);
                var txt = Ui.Box(item).Col();
                Ui.Text(txt, f.nameKo, 15, Ui.Ink, true);
                Ui.Text(txt, $"{Mathf.RoundToInt(f.lengthCm)}cm · {f.dateText}", 12, Ui.Sub);
                if (now) { Ui.Spacer(txt, 2); Ui.Text(txt, "따라가는 중", 11, Ui.Hex("#FFE7A8")); }
            }
            Ui.Spacer(drawer, 6);
            Ui.Text(drawer, $"처음부터 있던 물고기 {builtIn}마리", 12, Ui.Faint);
            Ui.Spacer(drawer, 10);
            var settingsBtn = Ui.Btn(drawer, OpenSettings).H(44).R(12).Bd(1, Ui.Line);
            settingsBtn.Add(new Icon(Icon.Kind.Gear, 18, Ui.Ink));
            Ui.Spacer(settingsBtn, 8);
            Ui.Text(settingsBtn, "서버 설정", 14, Ui.Ink);
        }

        void OpenSettings()
        {
            var dim = OpenOverlay();
            dim.Center();
            var card = Ui.Box(dim).W(Mathf.Min(440, LayerW - 32)).Col().R(18).Bg(Ui.Panel).Bd(1, Ui.Line).P(18, 22, 18, 22);
            var head = Ui.Box(card).Row();
            Ui.Text(head, "서버 설정", 20, Ui.Ink, true).Grow();
            var close = Ui.Btn(head, CloseOverlay).Size(36, 36).Round().Bg(Ui.Field);
            close.Add(new Icon(Icon.Kind.Close, 16, Ui.Ink));
            Ui.Spacer(card, 10);

            Ui.Text(card, "서버 주소 (PC 터널 주소)", 12, Ui.Sub);
            Ui.Spacer(card, 4);
            var url = Ui.TextInput(card, AppConfig.ServerUrl);
            url.keyboardType = TouchScreenKeyboardType.URL;
            Ui.Spacer(card, 10);
            Ui.Text(card, "접근 토큰", 12, Ui.Sub);
            Ui.Spacer(card, 4);
            var token = Ui.TextInput(card, AppConfig.Token, password: true);
            Ui.Spacer(card, 10);
            var status = Ui.Text(card, " ", 12, Ui.Sub);
            status.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(card, 12);

            var buttons = Ui.Box(card).Row();
            Ui.BigButton(buttons, "연결 확인", false, () =>
            {
                AppConfig.ServerUrl = url.value;
                AppConfig.Token = token.value;
                status.text = "확인하는 중…";
                status.style.color = Ui.Sub;
                StartCoroutine(SonMatApi.Health((ok, msg) =>
                {
                    status.text = ok ? "연결됐어요 · 모델 준비 완료" : "연결 안 됨: " + msg;
                    status.style.color = ok ? Ui.Mint : Ui.Amber;
                }));
            });
            Ui.Spacer(buttons, 10);
            Ui.BigButton(buttons, "저장", true, () =>
            {
                AppConfig.ServerUrl = url.value;
                AppConfig.Token = token.value;
                CloseOverlay();
                Toast("서버 설정을 저장했어요");
            });
        }

        // ================= 알림 =================

        void Toast(string message)
        {
            toastHost.Clear();
            var t = Ui.Pill(toastHost, Ui.A(Ui.Deep, 0.92f), 10, 18).Bd(1, Ui.A(Ui.Mint, 0.5f));
            t.style.marginBottom = 100;
            Ui.Text(t, message, 14, Ui.Ink);
            t.schedule.Execute(() => t.RemoveFromHierarchy()).StartingIn(2800);
        }

        // ================= 테스트 자동 진행 =================

        static void Dump(VisualElement e, int depth)
        {
            if (depth > 7) return;
            string t = e is TextElement te ? " \"" + te.text + "\"" : "";
            Debug.Log($"[SonMat.ui] {new string(' ', depth * 2)}{e.GetType().Name}{t} {e.layout} shrink={e.resolvedStyle.flexShrink} w={e.resolvedStyle.width}");
            foreach (var c in e.Children()) Dump(c, depth + 1);
        }

        IEnumerator TestDriver()
        {
            if (AppConfig.HasFlag("-testDump"))
            {
                yield return new WaitForSeconds(1f);
                for (var e = root; e != null; e = e.parent)
                    Debug.Log($"[SonMat.ui] chain {e.GetType().Name} {e.name} {e.layout} pos={e.resolvedStyle.position} w={e.resolvedStyle.width} grow={e.resolvedStyle.flexGrow}");
                Dump(layer, 0);
            }
            string screen = AppConfig.Arg("-testScreen");
            bool flow = AppConfig.HasFlag("-testFlow");
            if (screen == null && !flow) yield break;
            while (FishTank.Instance == null || !FishTank.Instance.IsReady) yield return null;
            yield return new WaitForSeconds(1.5f);

            switch (screen)
            {
                case "camera": OpenCamera(); break;
                case "list": OpenList(); break;
                case "tide": ShowTide(); break;
                case "follow": // 마지막으로 넣은 물고기(없으면 아무 물고기)를 따라가기
                {
                    FishInfo pick = null;
                    foreach (var f in FishTank.Instance.Fishes) if (f != null && (pick == null || f.caughtByUser)) pick = f;
                    StartFollow(pick);
                    break;
                }
                case "settings": OpenSettings(); break;
                case "feed": // 사료 두 번 뿌리기
                    ShowHome();
                    FeedFish();
                    yield return new WaitForSeconds(0.8f);
                    FeedFish();
                    break;
                case "mouth": // 감성돔을 따라가며 크게 보고, 계속 먹는 입 모양
                {
                    ShowHome();
                    FishInfo pick = null;
                    foreach (var f in FishTank.Instance.Fishes) if (f != null && f.species == "gamseongdom") { pick = f; break; }
                    if (pick == null) break;
                    StartFollow(pick);
                    var body = pick.GetComponent<FishBody>();
                    for (int i = 0; i < 40; i++) { body.Chomp(1); yield return new WaitForSeconds(0.45f); }
                    break;
                }
                case "flutter": // 감성돔을 누른 것처럼
                {
                    ShowHome();
                    yield return new WaitForSeconds(2f);
                    foreach (var f in FishTank.Instance.Fishes)
                    {
                        if (f == null || f.species != "gamseongdom") continue;
                        var sp = Camera.main.WorldToScreenPoint(f.transform.position);
                        OnTankTap(new Vector2(sp.x - 30f, sp.y), RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y)));
                        HideInfo(); // 테스트에선 파닥이는 모습을 보려고 카드는 숨긴다
                        for (int i = 0; i < 12; i++)
                        {
                            var p2 = Camera.main.WorldToScreenPoint(f.transform.position);
                            Debug.Log($"[SonMat.test] flutter t={Time.time:0.00} screen={p2.x:0},{Screen.height - p2.y:0}");
                            yield return new WaitForSeconds(0.1f);
                        }
                        break;
                    }
                    break;
                }
                case "decor":
                    ShowDecorate();
                    var all = FishTank.Instance.Decor;
                    if (all.Count > 0) SelectDecor(all[all.Count - 1]);
                    break;
                case "decorfold": // 상점 접고, 마지막 장식을 골라 1.6배로 키운 화면
                    ShowDecorate();
                    SetShopOpen(false);
                    var all2 = FishTank.Instance.Decor;
                    if (all2.Count > 0) { SelectDecor(all2[all2.Count - 1]); ScaleSelected(1.6f); }
                    break;
                case "decorclear":
                    ShowDecorate();
                    ConfirmClearDecor();
                    break;
                case "info":
                    foreach (var f in FishTank.Instance.Fishes)
                    {
                        if (f == null || f.species != "gamseongdom") continue;
                        var sp = Camera.main.WorldToScreenPoint(f.transform.position);
                        ShowInfo(f, RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(sp.x, Screen.height - sp.y)));
                        infoHideAt = Time.time + 60f;
                        break;
                    }
                    break;
            }

            if (!flow) yield break;
            OpenCamera();
            yield return new WaitForSeconds(1.5f);
            Shoot();
            while (view == View.Processing) yield return null;
            if (AppConfig.HasFlag("-testDump")) { yield return null; yield return null; Dump(layer, 0); }
            if (view == View.Result && AppConfig.HasFlag("-testAutoAdd"))
            {
                yield return new WaitForSeconds(2.5f);
                AddToTank();
            }
        }
    }
}
