#if UNITY_EDITOR_WIN
using System;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

public static class ResoPonConversionWindowSmoke
{
    public static void Run()
    {
        var original = Selection.activeObject;
        var root = new GameObject("Window smoke");
        var path = AssetDatabase.GenerateUniqueAssetPath("Assets/WindowSmoke.prefab");
        try
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Check("Assets/ResoPonで変換", prefab, root);
            Check("GameObject/ResoPonで変換", root, prefab);
            Debug.Log("PASS: ResoPon conversion window waits for explicit start for Prefab and GameObject");
        }
        finally
        {
            Selection.activeObject = original;
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.DeleteAsset(path);
        }
    }

    private static void Check(string menu, GameObject selected, GameObject replacement)
    {
        Selection.activeObject = selected;
        if (!EditorApplication.ExecuteMenuItem(menu)) throw new Exception(menu);
        var windows = Resources.FindObjectsOfTypeAll<ResoPonPrefabConverter>();
        if (windows.Length != 1) throw new Exception("Expected one conversion window");
        var window = windows[0];
        try
        {
            var view = window.rootVisualElement;
            var field = view.Q<ObjectField>();
            var options = view.Q<Foldout>();
            var start = view.Q<Button>(name: "start-conversion");
            if (field == null || field.value != selected || options == null || options.value ||
                start == null || !start.enabledInHierarchy)
                throw new Exception("Expected selection, collapsed options and enabled start button for " + menu);
            field.value = null;
            if (start.enabledInHierarchy) throw new Exception("Start requires an object");
            field.value = replacement;
            if (!start.enabledInHierarchy) throw new Exception("Cannot change conversion target");
            options.value = true;
            var offset = options.Q<TextField>();
            offset.value = "NaN";
            if (start.enabledInHierarchy) throw new Exception("Non-finite offsets cannot be passed to ResoPon");
            offset.value = "-0.02";
            options.value = false;
            if (!start.enabledInHierarchy || offset.value != "-0.02")
                throw new Exception("Collapsing options lost the edited offset");
        }
        finally
        {
            window.Close();
        }
    }
}
#endif
