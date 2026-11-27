using UnityEngine;

namespace SonMat.Tank
{
    /// <summary>
    /// 고른 물고기 따라가기: 카메라가 부드럽게 확대해 물고기를 화면 가운데에 두고,
    /// 위에서 햇살 한 줄기가 그 물고기를 비춘다 (나머지는 살짝 어둡게).
    /// 카메라 기본 위치·화각은 FishTank.FitCamera 가 매 프레임 정하고, 이 컴포넌트가 그 위에 확대·이동을 얹는다.
    /// </summary>
    public class TankFocus : MonoBehaviour
    {
        const float PitchDeg = 2.5f;     // FishTank.FitCamera 의 카메라 기울기와 같아야 한다
        const float ScreenShare = 0.3f;  // 확대했을 때 물고기 길이가 화면 너비에서 차지하는 비율
        const float MinZoom = 1.35f, MaxZoom = 2.6f;

        FishInfo target;
        FishBody targetBody;
        Renderer targetRenderer;
        bool active;
        float zoom = 1f, zoomVel;
        Vector2 offset, offsetVel;
        float strength, strengthVel;
        Vector3 lastCenter;
        float lastLength = 1f;

        Transform quad;
        Material mat;

        public FishInfo Target => active ? target : null;

        public void Init(Shader shader, Transform cameraTransform)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = "FocusLight";
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(cameraTransform, false);
            mat = new Material(shader);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            quad = go.transform;
            go.SetActive(false);
        }

        public void Focus(FishInfo fish)
        {
            if (fish == null) { Clear(); return; }
            target = fish;
            targetBody = fish.GetComponent<FishBody>();
            targetRenderer = fish.GetComponent<Renderer>() ?? fish.GetComponentInChildren<Renderer>();
            active = targetRenderer != null;
        }

        /// <summary>따라가기 끝. instant 면 확대·빛을 바로 되돌린다 (다른 화면으로 넘어갈 때).</summary>
        public void Clear(bool instant = false)
        {
            active = false;
            target = null;
            if (!instant) return;
            zoom = 1f; zoomVel = 0f;
            offset = offsetVel = Vector2.zero;
            strength = strengthVel = 0f;
            if (quad != null) quad.gameObject.SetActive(false);
        }

        /// <summary>FitCamera 가 기본 위치·화각을 정한 직후에 부른다.</summary>
        /// <param name="limitHalfW">카메라가 볼 수 있는 가로 범위 (월드 x 반너비, 유리면 기준). 가로 화면은 기본 화면 폭, 세로 화면은 수조 폭.</param>
        public void Apply(Camera cam, Vector3 basePos, float baseFov, float dist, float limitHalfW)
        {
            if (active && (target == null || targetRenderer == null)) { active = false; target = null; } // 물고기가 사라짐

            float halfV0 = Mathf.Tan(baseFov * 0.5f * Mathf.Deg2Rad);
            float W0 = dist * halfV0 * cam.aspect, H0 = dist * halfV0; // 기본 화면이 유리면(z=0)에서 덮는 반너비·반높이

            float wantZoom = 1f;
            Vector2 wantOff = Vector2.zero;
            if (active)
            {
                lastCenter = targetRenderer.bounds.center;
                lastLength = targetBody != null ? targetBody.Length : Mathf.Max(targetRenderer.bounds.size.x, 0.3f);
                float depthK = (dist + Mathf.Max(lastCenter.z, 0f)) / dist; // 안쪽 물고기는 작게 보이니 더 확대
                wantZoom = Mathf.Clamp(ScreenShare * 2f * W0 * depthK / Mathf.Max(lastLength, 0.1f), MinZoom, MaxZoom);
                // 카메라가 기울어 있으니, 물고기가 화면 가운데 오도록 카메라를 물고기 위쪽으로 조금 더 올린다
                wantOff.x = lastCenter.x - basePos.x;
                wantOff.y = lastCenter.y + (lastCenter.z + dist) * Mathf.Tan(PitchDeg * Mathf.Deg2Rad) - basePos.y;
            }

            zoom = Mathf.SmoothDamp(zoom, wantZoom, ref zoomVel, 0.8f);
            offset = Vector2.SmoothDamp(offset, wantOff, ref offsetVel, 0.5f);
            // 기본 화면 밖(수조 바깥)이 보이지 않도록
            float mx = Mathf.Max(0f, limitHalfW - W0 / zoom), my = Mathf.Max(0f, H0 - H0 / zoom);
            offset.x = Mathf.Clamp(basePos.x + offset.x, -mx, mx) - basePos.x;
            offset.y = Mathf.Clamp(offset.y, -my, my);

            cam.fieldOfView = 2f * Mathf.Atan(halfV0 / zoom) * Mathf.Rad2Deg;
            cam.transform.position = basePos + (Vector3)offset;

            strength = Mathf.SmoothDamp(strength, active ? 1f : 0f, ref strengthVel, active ? 0.35f : 0.25f);
            bool show = strength > 0.01f;
            if (quad.gameObject.activeSelf != show) quad.gameObject.SetActive(show);
            if (!show) return;

            // 화면을 덮는 사각형 (가까운 면 바로 앞)
            float qd = cam.nearClipPlane + 0.02f;
            float qh = 2f * qd * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            quad.localPosition = new Vector3(0f, 0f, qd);
            quad.localRotation = Quaternion.identity;
            quad.localScale = new Vector3(qh * cam.aspect * 1.02f, qh * 1.02f, 1f);

            Vector3 v = cam.WorldToViewportPoint(lastCenter);
            float depth = Mathf.Max(v.z, 0.5f);
            float screenH = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float radius = Mathf.Clamp(lastLength * 0.62f / screenH, 0.06f, 0.42f);
            mat.SetVector("_Center", new Vector4(v.x, v.y, 0f, 0f));
            mat.SetFloat("_Radius", radius);
            mat.SetFloat("_Aspect", cam.aspect);
            mat.SetFloat("_BeamTopX", v.x + 0.1f); // 오른쪽 위에서 비스듬히 내려오는 햇살
            mat.SetFloat("_Strength", strength);
        }
    }
}
