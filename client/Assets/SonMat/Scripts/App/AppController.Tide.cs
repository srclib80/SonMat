using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using SonMat.Tank;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace SonMat.App
{
    /// <summary>
    /// '물때' 화면 (수조 대신 시작 화면으로 고를 수 있다).
    /// 지금 위치(GPS) 또는 고른 낚시 포인트의 물때·조위·날씨를 서버(/v1/conditions)에서 받아
    /// 바닷가 장면(TideScene)과 정보 카드·오늘 조위 그래프로 보여준다.
    ///
    /// 테스트용 실행 인자: -testLatLon 34.83,128.43  -testTide 0~1  -testWeather rain|storm|snow|sleet|wind|clear  -testHour 0~24
    /// </summary>
    public partial class AppController
    {
        const string KeyStartView = "sonmat.startView";
        const string KeyTidePoint = "sonmat.tidePoint";   // "gps" 또는 포인트 이름
        const string KeyLastLat = "sonmat.lastLat", KeyLastLon = "sonmat.lastLon";
        const float RefreshSec = 600f;

        static readonly (string name, float lat, float lon)[] Points =
        {
            ("인천", 37.452f, 126.592f), ("안산 탄도", 37.192f, 126.647f), ("태안 안흥", 36.674f, 126.130f),
            ("보령 대천", 36.330f, 126.513f), ("군산", 35.975f, 126.563f), ("부안 위도", 35.617f, 126.300f),
            ("목포", 34.779f, 126.375f), ("진도", 34.377f, 126.308f), ("완도", 34.315f, 126.759f),
            ("여수", 34.747f, 127.765f), ("통영", 34.828f, 128.434f), ("거제", 34.801f, 128.699f),
            ("부산", 35.096f, 129.035f), ("울산", 35.502f, 129.387f), ("포항", 36.047f, 129.384f),
            ("울진 후포", 36.677f, 129.453f), ("동해 묵호", 37.550f, 129.116f), ("속초", 38.207f, 128.594f),
            ("제주", 33.527f, 126.543f), ("서귀포", 33.240f, 126.561f), ("울릉도", 37.491f, 130.913f),
        };

        static string StartView
        {
            get => PlayerPrefs.GetString(KeyStartView, "tank");
            set { PlayerPrefs.SetString(KeyStartView, value); PlayerPrefs.Save(); }
        }

        Conditions tideData;
        string tidePlace = "";
        string tideStatus = "";
        float tideFetchedAt = -999f, tideUiNext;
        bool tideLoading;
        Label tPlace, tName, tTag, tSub, tFlow, tNow, tNext1, tNext2, tSource, wTemp, wDesc, wWind, wWave, wHum;
        VisualElement tFlowIcon, tTagBox;
        TideChart tChart;

        /// <summary>마지막으로 고른 시작 화면(수조/물때)으로.</summary>
        void ShowMain()
        {
            if (StartView == "tide") ShowTide(); else ShowHome();
        }

        /// <summary>[수조 | 물때] 전환 버튼.</summary>
        void ViewSwitch(VisualElement parent, bool tideOn)
        {
            var box = Ui.Box(parent).Row().H(44).R(22).Bg(Ui.Glass).Bd(1, Ui.GlassBorder).P(4, 4);
            void Seg(string label, Icon.Kind icon, bool on, Action go)
            {
                var b = Ui.Btn(box, go).H(36).R(18).P(0, 12, 0, 10).Bg(on ? Ui.A(Color.white, 0.18f) : Color.clear);
                b.Add(new Icon(icon, 18, on ? Ui.Ink : Ui.Faint));
                Ui.Spacer(b, 5);
                Ui.Text(b, label, 13, on ? Ui.Ink : Ui.Faint, on);
            }
            Seg("수조", Icon.Kind.Fish, !tideOn, () => { if (tideOn) ShowHome(); });
            Seg("물때", Icon.Kind.Wave, tideOn, () => { if (!tideOn) ShowTide(); });
        }

        void ShowTide()
        {
            SetView(View.Tide, true);
            StartView = "tide";
            var scene = TideScene.Ensure();
            ApplyTideTestArgs(scene);
            scene.Show(true);

            // 위쪽: 장소 (누르면 포인트 고르기) · 화면 전환
            float m = portrait ? 16 : 20;
            var top = Ui.Box(layer).Abs(m, 16, m).Row();
            top.style.justifyContent = Justify.SpaceBetween;
            top.pickingMode = PickingMode.Ignore;
            var place = Ui.Btn(top, OpenPointPicker).H(44).R(22).Bg(Ui.Glass).Bd(1, Ui.GlassBorder).P(0, 16, 0, 12);
            place.Add(new Icon(Icon.Kind.Pin, 20, Ui.Hex("#FF9A6B")));
            Ui.Spacer(place, 8);
            tPlace = Ui.Text(place, "위치 확인 중", 14, Ui.Ink, true);
            Ui.Spacer(place, 6);
            var chev = new Icon(Icon.Kind.Chevron, 14, Ui.Faint);
            chev.style.rotate = new Rotate(90);
            place.Add(chev);
            if (portrait)
            {
                var top2 = Ui.Box(layer).Abs(m, 68, m).Row();
                top2.pickingMode = PickingMode.Ignore;
                ViewSwitch(top2, true);
            }
            else
            {
                var right = Ui.Box(top).Row();
                ViewSwitch(right, true);
            }
            float cardTop = portrait ? 124 : 72;

            // 왼쪽: 물때 카드
            var card = Ui.Box(layer).Abs(m, cardTop).W(portrait ? 206 : 238).Col().R(16).Bg(Ui.A(Ui.Glass, 0.8f)).Bd(1, Ui.GlassBorder).P(12, 14).Ignore();
            var nameRow = Ui.Box(card).Row();
            tName = Ui.Text(nameRow, "-", 26, Ui.Ink, true);
            Ui.Spacer(nameRow, 8);
            tTagBox = Ui.Pill(nameRow, Ui.A(Ui.Coral, 0.9f), 2, 8);
            tTag = Ui.Text(tTagBox, "", 11, Ui.CoralInk, true);
            tSub = Ui.Text(card, "", 11, Ui.Sub);
            tSub.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(card, 8);
            var flowRow = Ui.Box(card).Row();
            tFlowIcon = new Icon(Icon.Kind.Chevron, 18, Ui.Link, 2.6f);
            flowRow.Add(tFlowIcon);
            Ui.Spacer(flowRow, 4);
            tFlow = Ui.Text(flowRow, "", 16, Ui.Link, true);
            Ui.Spacer(flowRow, 8);
            tNow = Ui.Text(flowRow, "", 13, Ui.Ink);
            Ui.Spacer(card, 6);
            tNext1 = Ui.Text(card, "", 13, Ui.Ink);
            Ui.Spacer(card, 2);
            tNext2 = Ui.Text(card, "", 13, Ui.Ink);

            // 오른쪽: 날씨 카드
            var wc = Ui.Box(layer).Abs(float.NaN, cardTop, m).W(portrait ? 148 : 206).Col().R(16).Bg(Ui.A(Ui.Glass, 0.8f)).Bd(1, Ui.GlassBorder).P(12, 14).Ignore();
            var tRow = Ui.Box(wc).Row();
            wTemp = Ui.Text(tRow, "-", 26, Ui.Ink, true);
            Ui.Spacer(tRow, 8);
            wDesc = Ui.Text(portrait ? wc : tRow, "", 14, Ui.Ink, true); // 세로 화면은 폭이 좁아 아래 줄로
            Ui.Spacer(wc, 6);
            wWind = Ui.Text(wc, "", 13, Ui.Ink);
            wWind.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(wc, 2);
            wWave = Ui.Text(wc, "", 13, Ui.Ink);
            wWave.style.whiteSpace = WhiteSpace.Normal;
            Ui.Spacer(wc, 2);
            wHum = Ui.Text(wc, "", 12, Ui.Sub);

            // 아래: 오늘 조위 그래프
            var chartBox = (portrait ? Ui.Box(layer).Abs(m, float.NaN, m, 100) : Ui.Box(layer).Abs(20, float.NaN, float.NaN, 16).W(430)).Col().R(16).Bg(Ui.A(Ui.Glass, 0.8f)).Bd(1, Ui.GlassBorder).P(8, 12, 6, 12).Ignore();
            var chartHead = Ui.Box(chartBox).Row();
            Ui.Text(chartHead, "오늘 물높이", 12, Ui.Sub, true).Grow();
            tSource = Ui.Text(chartHead, "", 10, Ui.Faint);
            tChart = new TideChart();
            tChart.style.height = 74;
            chartBox.Add(tChart);

            // 잡은 물고기 찍기 (수조 화면과 같은 자리)
            var fabRow = Ui.Box(layer).Abs(float.NaN, float.NaN, 20, 16).Row();
            var fab = Ui.Btn(fabRow, OpenCamera).Size(72, 72).Round().Bg(Ui.Coral).Bd(4, Ui.A(Color.white, 0.9f));
            fab.Add(new Icon(Icon.Kind.Camera, 30, Ui.CoralInk, 2.2f));

            tideUiNext = 0f;
            if (tideData != null) scene.SetData(tideData);
            if (tideData == null || Time.time - tideFetchedAt > RefreshSec) StartCoroutine(LoadConditions());
            RefreshTideUI();
        }

        void ApplyTideTestArgs(TideScene scene)
        {
            var tt = AppConfig.Arg("-testTide");
            if (tt != null && float.TryParse(tt, NumberStyles.Float, CultureInfo.InvariantCulture, out var lv)) scene.ForceLevel01 = Mathf.Clamp01(lv);
            scene.ForceWeather = AppConfig.Arg("-testWeather");
            var th = AppConfig.Arg("-testHour");
            if (th != null && float.TryParse(th, NumberStyles.Float, CultureInfo.InvariantCulture, out var hr)) scene.ForceHour = hr;
            var tl = AppConfig.Arg("-testLunar");
            if (tl != null && int.TryParse(tl, out var ld)) scene.ForceLunarDay = ld;
            var tw = AppConfig.Arg("-testWave");
            if (tw != null && float.TryParse(tw, NumberStyles.Float, CultureInfo.InvariantCulture, out var wh)) scene.ForceWaveH = wh;
            var tws = AppConfig.Arg("-testWind");
            if (tws != null && float.TryParse(tws, NumberStyles.Float, CultureInfo.InvariantCulture, out var ws)) scene.ForceWind = ws;
        }

        void UpdateTide()
        {
            if (Time.time >= tideUiNext) { tideUiNext = Time.time + 1f; RefreshTideUI(); }
            if (!tideLoading && Time.time - tideFetchedAt > RefreshSec && tideFetchedAt > 0) StartCoroutine(LoadConditions());
        }

        // ---------------------------------------------------------------- 위치·자료 받기

        IEnumerator LoadConditions()
        {
            if (tideLoading) yield break;
            tideLoading = true;
            float lat, lon;
            string pref = PlayerPrefs.GetString(KeyTidePoint, "gps");
            int pi = Array.FindIndex(Points, p => p.name == pref);
            if (pi >= 0)
            {
                (lat, lon) = (Points[pi].lat, Points[pi].lon);
                tidePlace = Points[pi].name;
            }
            else
            {
                tideStatus = "현재 위치 확인 중…";
                RefreshTideUI();
                bool ok = false;
                float gLat = 0, gLon = 0;
                yield return Locate((s, a, b) => { ok = s; gLat = a; gLon = b; });
                if (!ok && PlayerPrefs.HasKey(KeyLastLat)) { ok = true; gLat = PlayerPrefs.GetFloat(KeyLastLat); gLon = PlayerPrefs.GetFloat(KeyLastLon); }
                if (!ok)
                {
                    (gLat, gLon) = (Points[10].lat, Points[10].lon); // 통영
                    Toast("위치를 받지 못해 통영 기준으로 보여드려요 · 위쪽에서 포인트를 고를 수 있어요");
                }
                var (nearIdx, km) = Nearest(gLat, gLon);
                if (km > 25f)
                {
                    // 바다에서 멀면 가장 가까운 포인트의 바다로
                    (lat, lon) = (Points[nearIdx].lat, Points[nearIdx].lon);
                    tidePlace = $"가까운 바다 · {Points[nearIdx].name}";
                }
                else
                {
                    (lat, lon) = (gLat, gLon);
                    tidePlace = $"현재 위치 · {Points[nearIdx].name} 근처";
                }
            }

            tideStatus = "날씨·물때 받는 중…";
            RefreshTideUI();
            Conditions got = null; string err = null;
            yield return SonMatApi.GetConditions(lat, lon, c => got = c, e => err = e);
            tideLoading = false;
            tideFetchedAt = Time.time;
            if (got == null)
            {
                tideStatus = err ?? "자료를 받지 못했어요";
                RefreshTideUI();
                yield break;
            }
            tideStatus = "";
            tideData = got;
            if (TideScene.Instance != null) TideScene.Instance.SetData(got);
            RefreshTideUI();
        }

        static (int idx, float km) Nearest(float lat, float lon)
        {
            int best = 0; float bestKm = float.MaxValue;
            for (int i = 0; i < Points.Length; i++)
            {
                float dy = (Points[i].lat - lat) * 111f;
                float dx = (Points[i].lon - lon) * 111f * Mathf.Cos(lat * Mathf.Deg2Rad);
                float km = Mathf.Sqrt(dx * dx + dy * dy);
                if (km < bestKm) { bestKm = km; best = i; }
            }
            return (best, bestKm);
        }

        IEnumerator Locate(Action<bool, float, float> done)
        {
            var test = AppConfig.Arg("-testLatLon");
            if (test != null)
            {
                var parts = test.Split(',');
                done(true, float.Parse(parts[0], CultureInfo.InvariantCulture), float.Parse(parts[1], CultureInfo.InvariantCulture));
                yield break;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation))
            {
                bool answered = false;
                var cb = new PermissionCallbacks();
                cb.PermissionGranted += _ => answered = true;
                cb.PermissionDenied += _ => answered = true;
                cb.PermissionDeniedAndDontAskAgain += _ => answered = true;
                Permission.RequestUserPermission(Permission.FineLocation, cb);
                float t = Time.realtimeSinceStartup;
                while (!answered && Time.realtimeSinceStartup - t < 60f) yield return null;
                if (!Permission.HasUserAuthorizedPermission(Permission.FineLocation)) { done(false, 0, 0); yield break; }
            }
#endif
            if (!Input.location.isEnabledByUser) { done(false, 0, 0); yield break; }
            Input.location.Start(500f, 100f);
            float t0 = Time.realtimeSinceStartup;
            while (Input.location.status == LocationServiceStatus.Initializing && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            if (Input.location.status != LocationServiceStatus.Running) { Input.location.Stop(); done(false, 0, 0); yield break; }
            var d = Input.location.lastData;
            Input.location.Stop();
            PlayerPrefs.SetFloat(KeyLastLat, d.latitude);
            PlayerPrefs.SetFloat(KeyLastLon, d.longitude);
            PlayerPrefs.Save();
            done(true, d.latitude, d.longitude);
        }

        void OpenPointPicker()
        {
            var dim = OpenOverlay();
            var drawer = Ui.Box(dim).Abs(0, 0, float.NaN, 0).W(300).Col().Bg(Ui.Panel).P(18, 18, 14, 18);
            drawer.style.borderRightWidth = 1; drawer.style.borderRightColor = Ui.Line;
            var head = Ui.Box(drawer).Row();
            Ui.Text(head, "어디 물때를 볼까요?", 18, Ui.Ink, true).Grow();
            var close = Ui.Btn(head, CloseOverlay).Size(36, 36).Round().Bg(Ui.Field);
            close.Add(new Icon(Icon.Kind.Close, 16, Ui.Ink));
            Ui.Spacer(drawer, 10);
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.Grow();
            scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
            scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            drawer.Add(scroll);
            string cur = PlayerPrefs.GetString(KeyTidePoint, "gps");

            void Item(string key, string label, string sub)
            {
                bool on = cur == key;
                var b = Ui.Btn(scroll, () =>
                {
                    PlayerPrefs.SetString(KeyTidePoint, key);
                    PlayerPrefs.Save();
                    CloseOverlay();
                    tideFetchedAt = -999f;
                    StartCoroutine(LoadConditions());
                }).Row().R(12).Bg(on ? Ui.A(Ui.Mint, 0.18f) : Ui.Field).P(10, 12);
                b.style.marginBottom = 6;
                if (on) b.Bd(1, Ui.A(Ui.Mint, 0.6f));
                b.Add(new Icon(key == "gps" ? Icon.Kind.Pin : Icon.Kind.Wave, 18, on ? Ui.Mint : Ui.Sub));
                Ui.Spacer(b, 10);
                var col = Ui.Box(b).Col();
                Ui.Text(col, label, 14, Ui.Ink, true);
                if (sub != null) Ui.Text(col, sub, 11, Ui.Sub);
            }
            Item("gps", "현재 위치", "GPS로 지금 있는 곳의 물때");
            foreach (var p in Points) Item(p.name, p.name, null);
        }

        // ---------------------------------------------------------------- 표시

        static string Hm(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).ToOffset(TimeSpan.FromHours(9)).ToString("HH:mm");

        string FmtH(float cm)
        {
            if (tideData?.tide?.datum == "평균해면") return (cm >= 0 ? "+" : "") + (cm / 100f).ToString("0.0", CultureInfo.InvariantCulture) + "m";
            return Mathf.RoundToInt(cm) + "cm";
        }

        static string WindName(float deg)
        {
            string[] n = { "북", "북동", "동", "남동", "남", "남서", "서", "북서" };
            return n[Mathf.RoundToInt(Mathf.Repeat(deg, 360f) / 45f) % 8] + "풍";
        }

        static string WeatherName(WeatherNow w)
        {
            if (w == null) return "";
            string s = w.precip switch
            {
                "rain" => w.rain_mm >= 8 ? "강한 비" : "비",
                "snow" => "눈",
                "sleet" => "진눈깨비",
                _ => w.cloud < 0.25f ? "맑음" : w.cloud < 0.6f ? "구름 조금" : w.cloud < 0.85f ? "구름 많음" : "흐림",
            };
            return w.lightning ? s + " · 번개" : s;
        }

        void RefreshTideUI()
        {
            if (view != View.Tide || tName == null) return;
            var c = tideData;
            tPlace.text = string.IsNullOrEmpty(tidePlace) ? "위치 확인 중" : tidePlace;
            if (c == null)
            {
                tName.text = "-";
                tTagBox.style.display = DisplayStyle.None;
                tSub.text = tideStatus;
                tFlow.text = ""; tNow.text = ""; tNext1.text = ""; tNext2.text = "";
                tFlowIcon.style.display = DisplayStyle.None;
                return;
            }
            long now = TideScene.NowUnix;
            var md = c.mulddae;
            tName.text = md?.name ?? "-";
            bool hasTag = !string.IsNullOrEmpty(md?.tag);
            tTagBox.style.display = hasTag ? DisplayStyle.Flex : DisplayStyle.None;
            if (hasTag)
            {
                tTag.text = md.tag;
                tTagBox.style.backgroundColor = md.tag == "사리" ? Ui.A(Ui.Coral, 0.9f) : Ui.A(Ui.Link, 0.85f);
            }
            tSub.text = !string.IsNullOrEmpty(tideStatus) ? tideStatus : $"음력 {c.lunar_day}일 · {md?.system} · {TideScene.MoonName(c.lunar_day)}";

            bool has = TideScene.HeightAt(c, now, out float h);
            tFlowIcon.style.display = has ? DisplayStyle.Flex : DisplayStyle.None;
            if (has)
            {
                bool rising = TideScene.Rising(c, now);
                tFlow.text = rising ? "밀물" : "썰물";
                tFlow.style.color = rising ? Ui.Link : Ui.Amber;
                ((Icon)tFlowIcon).SetColor(rising ? Ui.Link : Ui.Amber);
                tFlowIcon.style.rotate = new Rotate(rising ? -90 : 90);
                tNow.text = $"지금 {FmtH(h)}";
            }
            else { tFlow.text = "조위 자료 없음"; tNow.text = ""; }

            var n1 = TideScene.NextExtreme(c, now);
            var n2 = TideScene.NextExtreme(c, now, null, 1);
            string Ex(TideExtreme e) => e == null ? "" : $"{(e.High ? "만조" : "간조")}  {Hm(e.t)}  ·  {FmtH(e.h)}";
            tNext1.text = Ex(n1);
            tNext2.text = Ex(n2);

            var w = c.weather;
            if (w != null)
            {
                wTemp.text = w.temp > -100 ? $"{Mathf.RoundToInt(w.temp)}°" : "-";
                wDesc.text = WeatherName(w);
                wWind.text = $"바람  {WindName(w.wind_dir)} {w.wind_speed.ToString("0.0", CultureInfo.InvariantCulture)}m/s{(portrait ? "\n" : " · ")}{TideScene.WindStrengthName(w.wind_speed)}";
                wWave.text = w.wave_height > -100 ? $"파고  {w.wave_height.ToString("0.0", CultureInfo.InvariantCulture)}m · {TideScene.SeaStateName(w.wave_height)}" : "";
                wHum.text = w.humidity > -100 ? $"습도 {Mathf.RoundToInt(w.humidity)}%" : "";
            }
            string src = c.tide?.source == "Open-Meteo" ? "조위: Open-Meteo 추정 (참고용)" : $"조위: {c.tide?.source}";
            if (!string.IsNullOrEmpty(c.tide?.station)) src += $" · 기준항 {c.tide.station}";
            tSource.text = $"{src} · 날씨: {w?.source}";
            tChart.Set(c, now, FmtH);
        }

        /// <summary>오늘(0~24시) 조위 곡선 + 지금 위치 + 만조·간조 표시.</summary>
        class TideChart : VisualElement
        {
            Conditions c;
            long now;
            readonly List<Label> labels = new();
            Func<float, string> fmt;

            public TideChart()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Draw;
                RegisterCallback<GeometryChangedEvent>(_ => Relabel());
            }

            public void Set(Conditions data, long t, Func<float, string> format)
            {
                bool changed = data != c;
                c = data; now = t; fmt = format;
                MarkDirtyRepaint();
                if (changed) Relabel();
            }

            long DayStart()
            {
                var k = DateTimeOffset.FromUnixTimeSeconds(now).ToOffset(TimeSpan.FromHours(9));
                return new DateTimeOffset(k.Year, k.Month, k.Day, 0, 0, 0, TimeSpan.FromHours(9)).ToUnixTimeSeconds();
            }

            bool Range(out float lo, out float hi)
            {
                lo = float.MaxValue; hi = float.MinValue;
                long d0 = DayStart();
                for (long t = d0; t <= d0 + 86400; t += 900)
                    if (TideScene.HeightAt(c, t, out float h)) { lo = Mathf.Min(lo, h); hi = Mathf.Max(hi, h); }
                if (lo > hi) return false;
                float pad = (hi - lo) * 0.22f + 5f;
                lo -= pad; hi += pad * 1.3f;
                return true;
            }

            Vector2 P(long t, float h, float lo, float hi)
            {
                var r = contentRect;
                long d0 = DayStart();
                return new Vector2((t - d0) / 86400f * r.width, r.height - (h - lo) / (hi - lo) * r.height);
            }

            void Draw(MeshGenerationContext mgc)
            {
                var r = contentRect;
                if (c == null || r.width < 10 || !Range(out float lo, out float hi)) return;
                var p = mgc.painter2D;
                long d0 = DayStart();

                // 시간 눈금 (6시간마다)
                p.strokeColor = Ui.A(Color.white, 0.1f);
                p.lineWidth = 1;
                for (int hr = 6; hr < 24; hr += 6)
                {
                    float x = hr / 24f * r.width;
                    p.BeginPath(); p.MoveTo(new Vector2(x, 0)); p.LineTo(new Vector2(x, r.height)); p.Stroke();
                }

                var pts = new List<Vector2>();
                for (long t = d0; t <= d0 + 86400; t += 600)
                    if (TideScene.HeightAt(c, t, out float h)) pts.Add(P(t, h, lo, hi));
                if (pts.Count < 2) return;

                p.fillColor = Ui.A(Ui.Link, 0.18f);
                p.BeginPath();
                p.MoveTo(new Vector2(pts[0].x, r.height));
                foreach (var v in pts) p.LineTo(v);
                p.LineTo(new Vector2(pts[^1].x, r.height));
                p.ClosePath();
                p.Fill();

                p.strokeColor = Ui.Link;
                p.lineWidth = 2;
                p.lineJoin = LineJoin.Round;
                p.BeginPath();
                p.MoveTo(pts[0]);
                for (int i = 1; i < pts.Count; i++) p.LineTo(pts[i]);
                p.Stroke();

                if (c.tide?.extremes != null)
                    foreach (var e in c.tide.extremes)
                        if (e.t >= d0 && e.t <= d0 + 86400)
                        {
                            var q = P(e.t, e.h, lo, hi);
                            p.fillColor = e.High ? Ui.Link : Ui.Amber;
                            p.BeginPath(); p.Arc(q, 3f, Angle.Degrees(0), Angle.Degrees(360)); p.Fill();
                        }

                if (TideScene.HeightAt(c, now, out float hn))
                {
                    var q = P(now, hn, lo, hi);
                    p.strokeColor = Ui.A(Color.white, 0.55f);
                    p.lineWidth = 1;
                    p.BeginPath(); p.MoveTo(new Vector2(q.x, 0)); p.LineTo(new Vector2(q.x, r.height)); p.Stroke();
                    p.fillColor = Color.white;
                    p.BeginPath(); p.Arc(q, 4.5f, Angle.Degrees(0), Angle.Degrees(360)); p.Fill();
                    p.fillColor = Ui.Coral;
                    p.BeginPath(); p.Arc(q, 3f, Angle.Degrees(0), Angle.Degrees(360)); p.Fill();
                }
            }

            void Relabel()
            {
                foreach (var l in labels) l.RemoveFromHierarchy();
                labels.Clear();
                var r = contentRect;
                if (c?.tide?.extremes == null || r.width < 10 || !Range(out float lo, out float hi)) return;
                long d0 = DayStart();
                foreach (var e in c.tide.extremes)
                {
                    if (e.t < d0 || e.t > d0 + 86400) continue;
                    var q = P(e.t, e.h, lo, hi);
                    var l = Ui.Text(this, $"{Hm(e.t)}", 10, e.High ? Ui.Link : Ui.Amber, true);
                    l.style.position = Position.Absolute;
                    l.style.left = Mathf.Clamp(q.x - 14, 0, r.width - 30);
                    l.style.top = e.High ? Mathf.Max(q.y - 15, -4) : Mathf.Min(q.y + 4, r.height - 10);
                    labels.Add(l);
                }
                foreach (int hr in new[] { 0, 6, 12, 18 })
                {
                    var l = Ui.Text(this, $"{hr}시", 9, Ui.Faint);
                    l.style.position = Position.Absolute;
                    l.style.left = hr / 24f * r.width + 2;
                    l.style.bottom = -2;
                    labels.Add(l);
                }
            }
        }
    }
}
