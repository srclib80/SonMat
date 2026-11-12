using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SonMat.Tank.EditorTools
{
    public static class TankSceneMenu
    {
        /// <summary>수조 씬을 만들고(없으면) 빌드 목록에 등록한 뒤 연다.</summary>
        [MenuItem("SonMat/Create Tank Scene")]
        public static void CreateTankScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            BuildTools.EnsureScene();
            EditorSceneManager.OpenScene("Assets/SonMat/Scenes/Tank.unity");
            Debug.Log("[SonMat] 수조 씬 준비 완료 — Play 버튼을 누르세요.");
        }
    }
}
