using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using UnityEngine;
using UnityEngine.Networking;

namespace SuperNewRoles.Modules;

public static class PatcherUpdater
{
    // 非公式改造版（かるわか版）では、公式版へ自動で上書きする SuperNewRolesUpdatePatcher.dll は取得しない
    private const string OfficialUpdatePatcher = "SuperNewRolesUpdatePatcher.dll";
    private static readonly List<string> patchers =
    [
        "BepInEx.SplashScreen.Patcher.BepInEx6.dll",
        "BepInEx.SplashScreen.GUI.exe"
    ];
    private static readonly List<string> patchers_android =
    [
    ];
    private static readonly List<string> currentPatchers = ModHelpers.IsAndroid() ? patchers_android : patchers;
    public static void Initialize()
    {
        DisableOfficialUpdatePatcher();
        GameObject gameObject = new("PatcherUpdater");
        GameObject.DontDestroyOnLoad(gameObject);
        gameObject.AddComponent<PatcherUpdaterComponent>().StartCoroutine(CheckAndDownloadPatcher(gameObject).WrapToIl2Cpp());
    }
    /// <summary>公式の自動アップデーターが残っていたら無効化する（次回起動から改造版が公式版に戻されないように）</summary>
    private static void DisableOfficialUpdatePatcher()
    {
        string path = Path.Combine(BepInEx.Paths.PatcherPluginPath, OfficialUpdatePatcher);
        if (!File.Exists(path)) return;
        try
        {
            string disabled = path + ".karuwaka-disabled";
            if (File.Exists(disabled)) File.Delete(disabled);
            File.Move(path, disabled);
            Logger.Info("公式の自動アップデーターを無効化しました");
        }
        catch (Exception e)
        {
            Logger.Warning("公式の自動アップデーターを無効化できませんでした: " + e.Message);
        }
    }
    private static IEnumerator CheckAndDownloadPatcher(GameObject gameObject)
    {
        Logger.Info("Removing old patcher");
        foreach (string patcher in currentPatchers)
        {
            string nowFileName = BepInEx.Paths.PatcherPluginPath + "/" + patcher + ".old";
            try
            {
                if (File.Exists(nowFileName))
                    File.Delete(nowFileName);
            }
            catch (Exception e)
            {
                Logger.Error("Failed to delete old patcher: " + e.Message);
            }
        }

        Logger.Info("Old patcher removed");
        Logger.Info("Checking and downloading patcher");
        string baseUrl = GetChannelBaseUrl();
        Logger.Info("Base URL: " + baseUrl);
        UnityWebRequest request = UnityWebRequest.Get($"{baseUrl}patchers/data.json");
        Logger.Info("Request: " + request.url);
        yield return request.SendWebRequest();
        if (request.result != UnityWebRequest.Result.Success)
        {
            Logger.Error("Failed to download patcher data: " + request.error);
            yield break;
        }
        Logger.Info("Patcher data downloaded");
        string data = request.downloadHandler.text;
        Dictionary<string, object> patchersData = JsonParser.Parse(data) as Dictionary<string, object>;
        MD5 md5 = MD5.Create();
        foreach (string patcher in currentPatchers)
        {
            if (File.Exists(BepInEx.Paths.PatcherPluginPath + "/" + patcher))
            {
                // MD5チェック
                byte[] fileMD5 = md5.ComputeHash(File.ReadAllBytes(BepInEx.Paths.PatcherPluginPath + "/" + patcher));
                string md5String = BitConverter.ToString(fileMD5).Replace("-", "").ToLower();
                Logger.Info(patcher + " md5: " + md5String + " patcherData: " + patchersData[patcher]);
                if (patchersData.TryGetValue(patcher, out object value) && md5String.Equals(value as string, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Info(patcher + " exists");
                    continue;
                }
                Logger.Info(patcher + " md5 mismatch, downloading");
            }
            else
                Logger.Info(patcher + " does not exist, downloading");

            yield return DownloadPatcher(patcher).WrapToIl2Cpp();
            Logger.Info(patcher + " downloaded");
            continue;
        }
        GameObject.Destroy(gameObject);
    }
    private static IEnumerator DownloadPatcher(string fileName)
    {
        string baseUrl = GetChannelBaseUrl();
        string url = $"{baseUrl}patchers/{fileName}";
        Logger.Info("Downloading patcher: " + url);
        SNRHttpClient request = SNRHttpClient.Get(url);
        request.ignoreSslErrors = true;
        yield return request.SendWebRequest();
        if (request.error != null)
        {
            Logger.Error("Failed to download patcher: " + request.error);
            yield break;
        }
        Logger.Info("Patcher downloaded");
        string nowFileName = BepInEx.Paths.PatcherPluginPath + "/" + fileName;
        // ファイルが存在する場合はリネームしてから保存(これで次回起動時に適用される)
        if (File.Exists(nowFileName))
            File.Move(nowFileName, nowFileName + ".old");
        File.WriteAllBytes(nowFileName, request.downloadHandler.data);
    }

    private static string GetChannelBaseUrl()
    {
        string api = VersionUpdatesUI.ApiUrl;
        string channel = VersionConfigManager.GetChannel();
        if (string.IsNullOrEmpty(channel)) channel = "all";
        // ApiUrl は末尾/あり想定。念のため整形
        api = api.TrimEnd('/') + "/";
        return $"{api}channels/{channel}/";
    }
}

public class PatcherUpdaterComponent : MonoBehaviour
{
}