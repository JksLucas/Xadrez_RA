using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Android;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.ARCore;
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
        ConfigureAndroidIcon();
        ActivateAndroidProfile();
        ConfigureArCoreLoader();
        ConfigureArCoreRequirements();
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
        PlayerSettings.Android.applicationEntry = AndroidApplicationEntry.Activity;
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
    }

    private static void ConfigureAndroidIcon()
    {
        const string iconPath = "Assets/Settings/XadrezAppIcon.png";
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
        if (icon == null)
        {
            Debug.LogWarning("Ícone do Android não encontrado em " + iconPath);
            return;
        }

        var importer = AssetImporter.GetAtPath(iconPath) as TextureImporter;
        if (importer != null && (importer.textureCompression != TextureImporterCompression.Uncompressed || importer.mipmapEnabled))
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.maxTextureSize = 2048;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
            icon = AssetDatabase.LoadAssetAtPath<Texture2D>(iconPath);
        }

        var sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Android, IconKind.Application);
        var icons = new Texture2D[sizes.Length];
        for (int i = 0; i < icons.Length; i++)
            icons[i] = icon;

        PlayerSettings.SetIcons(NamedBuildTarget.Android, icons, IconKind.Application);

        var adaptiveIcons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive);
        for (int i = 0; i < adaptiveIcons.Length; i++)
        {
            var layers = new Texture2D[adaptiveIcons[i].maxLayerCount];
            for (int layer = 0; layer < layers.Length; layer++)
                layers[layer] = icon;
            adaptiveIcons[i].SetTextures(layers);
        }
        PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive, adaptiveIcons);

        Debug.Log("Ícone do app Android configurado a partir de " + iconPath);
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

    private static void ConfigureArCoreRequirements()
    {
        var settings = AssetDatabase.LoadAssetAtPath<ARCoreSettings>("Assets/XR/Settings/ARCoreSettings.asset");
        if (settings == null)
        {
            Debug.LogWarning("ARCoreSettings não encontrado; mantendo configuração atual do ARCore.");
            return;
        }

        settings.requirement = ARCoreSettings.Requirement.Optional;
        settings.depth = ARCoreSettings.Requirement.Optional;
        EditorUtility.SetDirty(settings);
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
