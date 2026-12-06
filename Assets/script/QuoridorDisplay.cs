using System;
using UnityEngine;

// Available in every scene, including the main menu and paused game.
public class QuoridorDisplay : MonoBehaviour
{
    static QuoridorDisplay instance;
    int windowWidth = 1280;
    int windowHeight = 720;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Initialize()
    {
        if (instance != null) return;
        var go = new GameObject("Display settings");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<QuoridorDisplay>();
        // Honor explicit command-line settings used by the QA runner.
        if (!Application.isEditor && Array.IndexOf(Environment.GetCommandLineArgs(), "-screen-fullscreen") < 0)
            instance.SetFullscreen(true);
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.F11)) Toggle();
    }

    public static void Toggle()
    {
        if (instance != null && !Application.isEditor) instance.SetFullscreen(!Screen.fullScreen);
    }

    void SetFullscreen(bool fullscreen)
    {
        if (fullscreen)
        {
            if (!Screen.fullScreen) { windowWidth = Screen.width; windowHeight = Screen.height; }
            var display = Screen.currentResolution;
            Screen.SetResolution(display.width, display.height, FullScreenMode.FullScreenWindow);
        }
        else
        {
            Screen.SetResolution(windowWidth, windowHeight, FullScreenMode.Windowed);
        }
    }
}
