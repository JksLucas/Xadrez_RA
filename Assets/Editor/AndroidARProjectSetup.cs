using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

[InitializeOnLoad]
public static class AndroidARProjectSetup
{
    private const string ProfilePath = "Assets/Settings/Build Profiles/Android™.asset";
    private const string XrSettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";

    static AndroidARProjectSetup()
    {
        EditorApplication.delayCall += ConfigureProject;
    }

    [MenuItem("Xadrez/Configurar Android + ARCore")]
    public static void ConfigureProject()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        ConfigureAndroidPlayer();
        ActivateAndroidProfile();
        ConfigureArCoreLoader();
        ConfigureArBackgroundForUrp();
        AssetDatabase.SaveAssets();
    }

    private static void ConfigureAndroidPlayer()
    {
        PlayerSettings.companyName = "Treezety";
        PlayerSettings.productName = "Xadrez AR";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.treezety.xadrezar");
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
    }

    private static void ActivateAndroidProfile()
    {
        var profile = BuildProfile.GetBuildProfileAtPath(ProfilePath);
        if (profile == null)
        {
            Debug.LogError("Perfil Android não encontrado em " + ProfilePath);
            return;
        }

        BuildProfile.SetActiveBuildProfile(profile);
    }

    private static void ConfigureArCoreLoader()
    {
        var settingsPerTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XrSettingsPath);
        if (settingsPerTarget == null)
        {
            Debug.LogError("XRGeneralSettingsPerBuildTarget não encontrado em " + XrSettingsPath);
            return;
        }

        if (!settingsPerTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android))
            settingsPerTarget.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);

        var settings = settingsPerTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
        settings.InitManagerOnStart = true;
        if (settings.Manager == null)
            settingsPerTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);

        settings = settingsPerTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
        settings.Manager.automaticLoading = true;
        settings.Manager.automaticRunning = true;
        if (!XRPackageMetadataStore.AssignLoader(settings.Manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android))
            Debug.LogError("Não foi possível habilitar ARCore. Confirme que os pacotes AR Foundation e ARCore terminaram de instalar.");

        EditorUtility.SetDirty(settings);
        EditorUtility.SetDirty(settings.Manager);
        EditorUtility.SetDirty(settingsPerTarget);
    }

    private static void ConfigureArBackgroundForUrp()
    {
        string[] rendererPaths =
        {
            "Assets/Settings/Mobile_Renderer.asset",
            "Assets/Settings/PC_Renderer.asset"
        };

        foreach (string rendererPath in rendererPaths)
        {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
            if (renderer == null)
                continue;

            if (!renderer.TryGetRendererFeature<ARBackgroundRendererFeature>(out _))
            {
                var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>();
                feature.name = "AR Background Renderer Feature";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
                EditorUtility.SetDirty(feature);
            }

            var serializedRenderer = new SerializedObject(renderer);
            var featureMap = serializedRenderer.FindProperty("m_RendererFeatureMap");
            featureMap.arraySize = renderer.rendererFeatures.Count;
            for (int i = 0; i < renderer.rendererFeatures.Count; i++)
            {
                if (renderer.rendererFeatures[i] != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(renderer.rendererFeatures[i], out string _, out long localId))
                    featureMap.GetArrayElementAtIndex(i).longValue = localId;
            }
            serializedRenderer.ApplyModifiedPropertiesWithoutUndo();
            renderer.SetDirty();
            EditorUtility.SetDirty(renderer);
        }
    }
}
