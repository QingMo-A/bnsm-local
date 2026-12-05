using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

public partial class LocalClientProbe
{
    private IEnumerator CheckLoginBranding()
    {
        foreach (string arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith("-bnsm-login-branding-output=")) folder = arg.Substring("-bnsm-login-branding-output=".Length);
        Directory.CreateDirectory(folder);
        var checks = new Dictionary<string, object>();
        FieldInfo page = typeof(ConnectDialog).GetField("pageType", BindingFlags.Instance | BindingFlags.NonPublic);
        ConnectDialog login = null;
        float until = Time.realtimeSinceStartup + 90;
        while (Time.realtimeSinceStartup < until)
        {
            login = UnityEngine.Object.FindObjectOfType<ConnectDialog>();
            if (login != null && login.gameObject.activeInHierarchy)
            {
                if ((ConnectDialog.PageType)page.GetValue(login) == ConnectDialog.PageType.Connect) break;
                login.SendMessage("OnLogin", SendMessageOptions.RequireReceiver);
            }
            yield return new WaitForSecondsRealtime(1);
        }
        checks["nativeServerSelectorReady"] = login != null && login.serverName != null && login.serverName.gameObject.activeInHierarchy;
        yield return new WaitForSecondsRealtime(6);
        int[,] sizes = { {1280,720}, {2340,1080}, {1024,768} };
        for (int i = 0; i < sizes.GetLength(0) && login != null; i++)
        {
            Screen.SetResolution(sizes[i,0], sizes[i,1], false);
            yield return new WaitForSecondsRealtime(1.5f);
            LocalBranding.ApplyLoginCredit(login);
            LocalBranding.ApplyLoginCredit(login);
            yield return global::LocalFrame.EndOfFrame();
            Transform parent = login.serverName.transform.parent;
            UILabel credit = parent.Find("Label_QingMoRevival").GetComponent<UILabel>();
            int count = 0;
            foreach (Transform child in parent) if (child.name == "Label_QingMoRevival") count++;
            Rect title = UiEntryRect(login.serverName), mark = UiEntryRect(credit);
            checks["oneCreditAfterRefresh"+i] = count == 1 && credit.text == "QingMo复活";
            checks["visibleCredit"+i] = mark.xMin >= 0 && mark.xMax <= Screen.width && mark.yMin >= 0 && mark.yMax <= Screen.height;
            checks["clearOfServerName"+i] = !mark.Overlaps(title);
            checks["passiveCredit"+i] = credit.GetComponentsInChildren<Collider>().Length == 0 && credit.GetComponent<UIEventListener>() == null;
            checks["nativeInputAvailable"+i] = UiOwnerClickableCount(login.gameObject) >= 2;
            ScreenCapture.CaptureScreenshot(Path.Combine(folder,"login-"+sizes[i,0]+"x"+sizes[i,1]+".png"));
            yield return new WaitForSecondsRealtime(.3f);
        }
        if (login != null) login.SendMessage("OnConnectServer", SendMessageOptions.RequireReceiver);
        until = Time.realtimeSinceStartup + 70;
        while (UnityEngine.SceneManagement.SceneManager.GetActiveScene().name != "Game" && Time.realtimeSinceStartup < until)
            yield return new WaitForSecondsRealtime(.5f);
        checks["normalLoginStillWorks"] = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Game";
        bool passed = errors == 0;
        foreach (object value in checks.Values) if (value is bool && !(bool)value) passed = false;
        File.WriteAllText(Path.Combine(folder,"login-branding-native.json"), LitJson.JsonMapper.ToJson(new { passed, checks, errors, deviceVerified=false, productionSaveUsed=false }));
        Application.Quit(passed ? 0 : 1);
    }
}
