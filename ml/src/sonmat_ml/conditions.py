"""낚시 지점의 날씨·물때 (앱 '물때' 화면용).

공공데이터포털 인증키(DATA_GO_KR_KEY)가 있으면 공식 데이터를 쓰고, 없거나 실패하면 Open-Meteo(가입 불필요)로 대신한다.
  날씨  기상청 초단기실황·초단기예보 (격자)          ← 대체: Open-Meteo forecast
  조위  국립해양조사원 TideBED 예측 조위 (위경도)    ← 대체: Open-Meteo marine (sea_level_height_msl, 평균해면 기준)
  파고  Open-Meteo marine (wave_height)
  물때  음력 날짜로 계산 (서해 7물때식 / 남·동해 8물때식). 음력 날짜는 천문 계산(삭 시각)으로 구한다.

결과는 지점별로 10분 캐시한다.
"""

from __future__ import annotations

import json
import math
import os
import threading
import time
import urllib.parse
import urllib.request
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

KST = timezone(timedelta(hours=9))
CACHE_SEC = 600
TIMEOUT = 12
_cache: dict[tuple, tuple[float, dict]] = {}
_cache_lock = threading.Lock()
DEBUG_DIR = Path(os.environ.get("SONMAT_DATA", "data/catches")).parent / "conditions_debug"


def _key() -> str:
    return os.environ.get("DATA_GO_KR_KEY", "").strip()


def _get_json(url: str, params: dict) -> dict:
    q = urllib.parse.urlencode(params, safe="")
    req = urllib.request.Request(f"{url}?{q}", headers={"User-Agent": "SonMat/0.1"})
    with urllib.request.urlopen(req, timeout=TIMEOUT) as r:
        body = r.read().decode("utf-8", "replace")
    try:
        return json.loads(body)
    except json.JSONDecodeError as e:  # 공공데이터포털은 키 오류 등을 XML 로 돌려준다
        raise RuntimeError(f"JSON 아님: {body[:200]}") from e


# ---------------------------------------------------------------- 음력 · 물때

def _new_moon_unix(k: int) -> float:
    """k번째 삭(新月) 시각 (Meeus, Astronomical Algorithms 49장 주요 항). 오차 수 분."""
    T = k / 1236.85
    jde = (2451550.09766 + 29.530588861 * k + 0.00015437 * T**2 - 0.000000150 * T**3 + 0.00000000073 * T**4)
    E = 1 - 0.002516 * T - 0.0000074 * T**2
    r = math.radians
    M = r(2.5534 + 29.10535670 * k - 0.0000014 * T**2 - 0.00000011 * T**3)
    Mp = r(201.5643 + 385.81693528 * k + 0.0107582 * T**2 + 0.00001238 * T**3 - 0.000000058 * T**4)
    F = r(160.7108 + 390.67050284 * k - 0.0016118 * T**2 - 0.00000227 * T**3 + 0.000000011 * T**4)
    Om = r(124.7746 - 1.56375588 * k + 0.0020672 * T**2 + 0.00000215 * T**3)
    jde += (-0.40720 * math.sin(Mp) + 0.17241 * E * math.sin(M) + 0.01608 * math.sin(2 * Mp)
            + 0.01039 * math.sin(2 * F) + 0.00739 * E * math.sin(Mp - M) - 0.00514 * E * math.sin(Mp + M)
            + 0.00208 * E * E * math.sin(2 * M) - 0.00111 * math.sin(Mp - 2 * F) - 0.00057 * math.sin(Mp + 2 * F)
            + 0.00056 * E * math.sin(2 * Mp + M) - 0.00042 * math.sin(3 * Mp) + 0.00042 * E * math.sin(M + 2 * F)
            + 0.00038 * E * math.sin(M - 2 * F) - 0.00024 * E * math.sin(2 * Mp - M) - 0.00017 * math.sin(Om))
    return (jde - 2440587.5) * 86400.0 - 69.0  # TT → UT (ΔT ≈ 69초)


def lunar_day(d: date) -> int:
    """한국 음력 날짜의 '일' (삭이 든 날이 1일, KST 기준)."""
    noon = datetime(d.year, d.month, d.day, 12, tzinfo=KST).timestamp()
    k = math.floor((noon / 86400.0 + 2440587.5 - 2451550.09766) / 29.530588861) + 1
    while True:
        nm = datetime.fromtimestamp(_new_moon_unix(k), KST).date()
        if nm <= d:
            return (d - nm).days + 1
        k -= 1


def mulddae(lday: int, west: bool) -> dict:
    """서해 7물때식 / 남·동해 8물때식. 음력 8일·23일이 조금."""
    off = (lday - 8) % 15
    if west:
        name = "조금" if off == 0 else "무시" if off == 1 else f"{off - 1}물"
        n = off - 1
        spring = 6 <= n <= 8
    else:
        name = "조금" if off == 0 else f"{off}물"
        n = off
        spring = 7 <= n <= 9
    neap = off in (14, 0, 1)
    return {"name": name, "system": "7물때식" if west else "8물때식",
            "tag": "사리" if spring else "조금 무렵" if neap else ""}


def is_west_sea(lat: float, lon: float) -> bool:
    return lon < 126.9 and lat > 34.3


# ---------------------------------------------------------------- 기상청 (격자 변환 + 초단기)

def kma_grid(lat: float, lon: float) -> tuple[int, int]:
    """위경도 → 기상청 동네예보 격자 (LCC)."""
    RE, GRID, SLAT1, SLAT2, OLON, OLAT, XO, YO = 6371.00877, 5.0, 30.0, 60.0, 126.0, 38.0, 43, 136
    D = math.pi / 180.0
    re = RE / GRID
    s1, s2, olon, olat = SLAT1 * D, SLAT2 * D, OLON * D, OLAT * D
    sn = math.log(math.cos(s1) / math.cos(s2)) / math.log(math.tan(math.pi * 0.25 + s2 * 0.5) / math.tan(math.pi * 0.25 + s1 * 0.5))
    sf = math.tan(math.pi * 0.25 + s1 * 0.5) ** sn * math.cos(s1) / sn
    ro = re * sf / math.tan(math.pi * 0.25 + olat * 0.5) ** sn
    ra = re * sf / math.tan(math.pi * 0.25 + lat * D * 0.5) ** sn
    theta = lon * D - olon
    theta = (theta + math.pi) % (2 * math.pi) - math.pi
    theta *= sn
    return int(ra * math.sin(theta) + XO + 0.5), int(ro - ra * math.cos(theta) + YO + 0.5)


PTY = {0: "none", 1: "rain", 2: "sleet", 3: "snow", 5: "rain", 6: "sleet", 7: "snow"}
KMA_BASE = "https://apis.data.go.kr/1360000/VilageFcstInfoService_2.0"


def _kma_items(op: str, base: datetime, nx: int, ny: int) -> list[dict]:
    d = _get_json(f"{KMA_BASE}/{op}", {
        "serviceKey": _key(), "pageNo": 1, "numOfRows": 200, "dataType": "JSON",
        "base_date": base.strftime("%Y%m%d"), "base_time": base.strftime("%H%M"), "nx": nx, "ny": ny})
    header = d.get("response", {}).get("header", {})
    if header.get("resultCode") != "00":
        raise RuntimeError(f"기상청 {op}: {header}")
    return d["response"]["body"]["items"]["item"]


def weather_kma(lat: float, lon: float, now: datetime) -> dict:
    nx, ny = kma_grid(lat, lon)
    nc = now - timedelta(minutes=40)  # 실황은 매시 정각 자료가 40분쯤 올라온다
    ncst = {i["category"]: float(i["obsrValue"]) for i in _kma_items("getUltraSrtNcst", nc.replace(minute=0), nx, ny)}
    fc = now - timedelta(minutes=45)  # 초단기예보는 매시 30분 발표, 45분쯤 올라온다
    sky, lgt = None, 0.0
    try:
        items = _kma_items("getUltraSrtFcst", fc.replace(minute=30), nx, ny)
        first = min(i["fcstDate"] + i["fcstTime"] for i in items)
        for i in items:
            if i["fcstDate"] + i["fcstTime"] == first:
                if i["category"] == "SKY": sky = int(i["fcstValue"])
                if i["category"] == "LGT": lgt = float(i["fcstValue"])
    except Exception:
        pass
    cloud = {1: 0.1, 3: 0.65, 4: 0.95}.get(sky, 0.4)
    pty = PTY.get(int(ncst.get("PTY", 0)), "none")
    if pty != "none": cloud = max(cloud, 0.9)
    return {"temp": ncst.get("T1H"), "precip": pty, "rain_mm": ncst.get("RN1", 0.0),
            "cloud": cloud, "wind_speed": ncst.get("WSD", 0.0), "wind_dir": ncst.get("VEC", 0.0),
            "humidity": ncst.get("REH"), "lightning": lgt > 0, "source": "기상청"}


# ---------------------------------------------------------------- Open-Meteo (대체)

def _wmo_precip(code: int) -> str:
    if code in (71, 73, 75, 77, 85, 86): return "snow"
    if code in (56, 57, 66, 67): return "sleet"
    if code in (51, 53, 55, 61, 63, 65, 80, 81, 82, 95, 96, 99): return "rain"
    return "none"


def weather_open_meteo(lat: float, lon: float) -> dict:
    d = _get_json("https://api.open-meteo.com/v1/forecast", {
        "latitude": f"{lat:.3f}", "longitude": f"{lon:.3f}", "timezone": "Asia/Seoul", "wind_speed_unit": "ms",
        "current": "temperature_2m,precipitation,weather_code,cloud_cover,wind_speed_10m,wind_direction_10m,relative_humidity_2m"})
    c = d["current"]
    code = int(c.get("weather_code") or 0)
    return {"temp": c.get("temperature_2m"), "precip": _wmo_precip(code), "rain_mm": c.get("precipitation", 0.0),
            "cloud": (c.get("cloud_cover") or 0) / 100.0, "wind_speed": c.get("wind_speed_10m", 0.0),
            "wind_dir": c.get("wind_direction_10m", 0.0), "humidity": c.get("relative_humidity_2m"),
            "lightning": code in (95, 96, 99), "source": "Open-Meteo"}


def marine_open_meteo(lat: float, lon: float) -> tuple[list[tuple[float, float]], float | None]:
    """(시각 unix, 조위 cm[평균해면 기준]) 시계열, 현재 파고 m."""
    d = _get_json("https://marine-api.open-meteo.com/v1/marine", {
        "latitude": f"{lat:.3f}", "longitude": f"{lon:.3f}", "timezone": "Asia/Seoul",
        "hourly": "sea_level_height_msl,wave_height", "past_days": 1, "forecast_days": 2})
    h = d["hourly"]
    series, wave = [], None
    now = time.time()
    best = 1e18
    for t, s, w in zip(h["time"], h["sea_level_height_msl"], h["wave_height"]):
        ts = datetime.fromisoformat(t).replace(tzinfo=KST).timestamp()
        if s is not None:
            series.append((ts, s * 100.0))
        if w is not None and abs(ts - now) < best:
            best, wave = abs(ts - now), w
    return series, wave


# ---------------------------------------------------------------- 국립해양조사원 TideBED

def _find_list(o):
    """응답 JSON 안에서 dict 들의 리스트(자료 행)를 찾는다 (필드 구조가 문서에 없어 유연하게)."""
    if isinstance(o, list) and o and all(isinstance(x, dict) for x in o):
        return o
    if isinstance(o, dict):
        for v in o.values():
            r = _find_list(v)
            if r: return r
    return None


def _parse_time(v) -> float | None:
    s = str(v).strip().replace("T", " ").replace("-", "").replace(":", "").replace(" ", "")
    for fmt in ("%Y%m%d%H%M%S", "%Y%m%d%H%M"):
        try:
            return datetime.strptime(s[: len(datetime.now().strftime(fmt))], fmt).replace(tzinfo=KST).timestamp()
        except ValueError:
            continue
    return None


def tide_tidebed(lat: float, lon: float, days: list[date]) -> tuple[list[tuple[float, float]], str | None]:
    series, station = [], None
    for d in days:
        raw = _get_json("https://apis.data.go.kr/1192136/tidebed", {
            "serviceKey": _key(), "lat": f"{lat:.5f}", "lot": f"{lon:.5f}", "reqDate": d.strftime("%Y%m%d"),
            "min": 10, "numOfRows": 300, "pageNo": 1, "type": "json"})
        rows = _find_list(raw)
        if not rows:
            DEBUG_DIR.mkdir(parents=True, exist_ok=True)
            (DEBUG_DIR / "tidebed_last.json").write_text(json.dumps(raw, ensure_ascii=False, indent=1)[:20000])
            raise RuntimeError(f"TideBED 자료 없음: {str(raw)[:200]}")
        DEBUG_DIR.mkdir(parents=True, exist_ok=True)
        (DEBUG_DIR / "tidebed_sample.json").write_text(json.dumps(rows[:3], ensure_ascii=False, indent=1))
        keys = rows[0].keys()
        # 선택지점(위경도) 예측 시각·조위 필드: 이름에 '기준항(bsc)'이 아닌 것을 우선
        tkeys = [k for k in keys if any(s in k.lower() for s in ("dt", "time", "tm"))]
        hkeys = [k for k in keys if any(s in k.lower() for s in ("tdlv", "tide", "hgt", "lvl", "lv"))]
        pick = lambda ks: sorted(ks, key=lambda k: ("bsc" in k.lower() or "base" in k.lower(), k))[0] if ks else None
        tk, hk = pick(tkeys), pick(hkeys)
        if tk is None or hk is None:
            raise RuntimeError(f"TideBED 필드를 알 수 없음: {list(keys)}")
        for r in rows:
            ts = _parse_time(r.get(tk))
            try:
                h = float(r.get(hk))
            except (TypeError, ValueError):
                continue
            if ts is not None:
                series.append((ts, h))
        for k in keys:
            if "nm" in k.lower() and station is None:
                station = str(rows[0][k])
    series.sort()
    return series, station


# ---------------------------------------------------------------- 만조·간조

def extremes(series: list[tuple[float, float]]) -> list[dict]:
    out = []
    for i in range(1, len(series) - 1):
        (t0, a), (t1, b), (t2, c) = series[i - 1], series[i], series[i + 1]
        if (b > a and b >= c) or (b < a and b <= c):
            # 세 점 포물선으로 꼭짓점 시각·높이 보정 (시간별 자료일 때 중요)
            den = a - 2 * b + c
            dt = (t2 - t0) / 2
            x = 0.5 * (a - c) / den if abs(den) > 1e-9 else 0.0
            x = max(-1.0, min(1.0, x))
            out.append({"t": int(t1 + x * dt), "h": round(b - 0.25 * (a - c) * x, 1), "type": "high" if b > a else "low"})
    # 같은 종류가 붙어 나오면(잔물결) 더 극단적인 것만
    merged: list[dict] = []
    for e in out:
        if merged and merged[-1]["type"] == e["type"]:
            if (e["h"] > merged[-1]["h"]) == (e["type"] == "high"):
                merged[-1] = e
            continue
        merged.append(e)
    return merged


# ---------------------------------------------------------------- 묶음

def conditions(lat: float, lon: float) -> dict:
    ck = (round(lat, 2), round(lon, 2))
    with _cache_lock:
        hit = _cache.get(ck)
        if hit and hit[0] > time.time():
            return hit[1]

    now = datetime.now(KST)
    today = now.date()
    errors = []
    weather = None
    if _key():
        try:
            weather = weather_kma(lat, lon, now)
        except Exception as e:
            errors.append(f"기상청: {e}")
    if weather is None:
        try:
            weather = weather_open_meteo(lat, lon)
        except Exception as e:
            errors.append(f"Open-Meteo 날씨: {e}")

    om_series, wave = [], None
    try:
        om_series, wave = marine_open_meteo(lat, lon)
    except Exception as e:
        errors.append(f"Open-Meteo 해양: {e}")

    series, station, tide_src, datum = [], None, None, None
    if _key():
        try:
            series, station = tide_tidebed(lat, lon, [today - timedelta(days=1), today, today + timedelta(days=1)])
            tide_src, datum = "국립해양조사원", "기본수준면"
        except Exception as e:
            errors.append(f"조위: {e}")
    if not series and om_series:
        series, tide_src, datum = om_series, "Open-Meteo", "평균해면"

    if weather is not None:
        weather["wave_height"] = wave
        for k in ("temp", "rain_mm", "wind_speed", "wind_dir", "humidity", "wave_height"):
            if weather.get(k) is None:
                weather[k] = -999.0  # 값 없음 (앱은 null 을 못 읽는다)
    lday = lunar_day(today)
    west = is_west_sea(lat, lon)
    t0 = datetime(today.year, today.month, today.day, tzinfo=KST).timestamp() - 6 * 3600
    t1 = t0 + 54 * 3600
    result = {
        "now": int(now.timestamp()),
        "lat": lat, "lon": lon,
        "weather": weather,
        "tide": {
            "source": tide_src, "datum": datum, "station": station,
            # 앱(JsonUtility)이 2차원 배열을 못 읽어서 시각·조위를 따로 보낸다
            "t": [int(t) for t, h in series if t0 <= t <= t1],
            "h": [round(h, 1) for t, h in series if t0 <= t <= t1],
            "extremes": [e for e in extremes(series) if t0 <= e["t"] <= t1],
        },
        "lunar_day": lday,
        "mulddae": mulddae(lday, west),
        "errors": errors,
    }
    if not series and weather is None:
        raise RuntimeError("; ".join(errors) or "자료 없음")
    with _cache_lock:
        _cache[ck] = (time.time() + CACHE_SEC, result)
    return result


if __name__ == "__main__":
    import sys
    la, lo = (float(sys.argv[1]), float(sys.argv[2])) if len(sys.argv) > 2 else (34.83, 128.43)
    r = conditions(la, lo)
    r["tide"]["t"] = f"{len(r['tide']['t'])}개"; r["tide"]["h"] = r["tide"]["h"][:6]
    print(json.dumps(r, ensure_ascii=False, indent=1))
