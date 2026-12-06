#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using QuoridorAI;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Opt-in integration checks in the real Unity player. Normal launches do not run this.
public class QuoridorRuntimeQA : MonoBehaviour
{
    [Serializable] public class Check { public string name; public bool passed; public string detail; }
    [Serializable] public class Results { public List<Check> checks = new List<Check>(); }
    readonly Results results = new Results();
    string output;
    string previousRecords;
    bool hadRecords;
    int previousFirst;
    int previousTime;
    GameSettings.AIDifficulty previousDifficulty;
    bool saved;
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        string[] args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "-qaSuite");
        if (index < 0 || index + 1 >= args.Length) return;
        var go = new GameObject("Quoridor runtime QA");
        DontDestroyOnLoad(go);
        var qa = go.AddComponent<QuoridorRuntimeQA>();
        qa.output = args[index + 1];
        Directory.CreateDirectory(qa.output);
        qa.StartCoroutine(qa.RunGuarded());
    }

    IEnumerator RunGuarded()
    {
        var routine = Run();
        while (true)
        {
            object next;
            try { if (!routine.MoveNext()) break; next = routine.Current; }
            catch (Exception e) { Record("QA execution", false, e.ToString()); break; }
            yield return next;
        }
        RestorePreferences();
        File.WriteAllText(Path.Combine(output, "results.json"), JsonUtility.ToJson(results, true));
        Debug.Log("QA_COMPLETE: " + results.checks.Count + " checks");
        Application.Quit();
    }

    IEnumerator Run()
    {
        previousFirst = GameSettings.FirstPlayer;
        previousTime = GameSettings.PlayTimeMinutes;
        previousDifficulty = GameSettings.Difficulty;
        hadRecords = PlayerPrefs.HasKey("GameRecords");
        previousRecords = PlayerPrefs.GetString("GameRecords", "");
        saved = true;
        GameSettings.FirstPlayer = 1;
        GameSettings.PlayTimeMinutes = 5;
        GameManager.SelectMode = GameManager.GameMode.PVP;
        yield return CheckRequestedFeatures();
        yield return SceneManager.LoadSceneAsync("SampleScene");
        yield return new WaitForSeconds(.3f);
        var gm = GameManager.Instance;
        var p1 = gm.player1.GetComponent<PlayerMovement>();
        var p2 = gm.player2.GetComponent<PlayerMovement>();
        Record("PVP starts with two cameras and ten walls", gm.cameraP1.isActiveAndEnabled && gm.cameraP2.isActiveAndEnabled && p1.remainingWalls == 10 && p2.remainingWalls == 10);
        var menu = gm.GetComponent<GameMenuUI>();
        Record("Runtime result/pause component attached", menu != null);
        var panelType = typeof(GameMenuUI).GetNestedType("Panel", BindingFlags.NonPublic);
        Record("Pause menu includes settings", Enum.IsDefined(panelType, "Settings"));
        Call(menu, "OpenPanel", Enum.Parse(panelType, "Pause"));
        float timer = gm.p1Timer;
        Vector3 pawn = p1.transform.position;
        yield return new WaitForSecondsRealtime(.4f);
        Record("Pause freezes timer and pawn", Mathf.Approximately(timer, gm.p1Timer) && pawn == p1.transform.position && Time.timeScale == 0);
        yield return Capture("pause.png");
        if (Enum.IsDefined(panelType, "Settings"))
        {
            Call(menu, "OpenPanel", Enum.Parse(panelType, "Settings"));
            Record("In-game settings keeps match paused", gm.isPaused && Time.timeScale == 0);
            yield return Capture("pause-settings.png");
        }
        Call(menu, "ClosePanel");
        Record("Resume restores time scale", !gm.isPaused && Time.timeScale == 1);

        Call(p1, "ToggleMode");
        p1.ghostWall.transform.position = new Vector3(-54, .5f, -66);
        Record("Stock/outside wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(600, .5f, 600);
        Record("Far outside wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(0, .5f, 0);
        Record("Off-grid wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(-42, .5f, -42);
        p1.ghostWall.transform.rotation = Quaternion.Euler(90, 0, 0);
        Physics.SyncTransforms();
        Record("Legal wall accepted", (bool)Call(p1, "IsValidPosition"));
        Call(p1, "PlaceWall");
        Record("Wall spends one stock and ends turn", p1.remainingWalls == 9 && gm.currentTurn == GameManager.TurnState.Player2);
        yield return null;
        Call(p2, "ToggleMode");
        p2.ghostWall.transform.position = new Vector3(-42, .5f, -42);
        p2.ghostWall.transform.rotation = Quaternion.Euler(90, 0, 0);
        Physics.SyncTransforms();
        Record("Overlapping wall rejected", !(bool)Call(p2, "IsValidPosition"));
        p2.ghostWall.transform.position = new Vector3(-42, .5f, -30);
        Record("Half-overlapping wall rejected", !(bool)Call(p2, "IsValidPosition"));
        p2.ghostWall.transform.position = new Vector3(-42, .5f, -42);
        p2.ghostWall.transform.rotation = Quaternion.Euler(90, 90, 0);
        Record("Crossing wall rejected", !(bool)Call(p2, "IsValidPosition"));
        gm.EndGame("Player 1", "항복");
        yield return null;
        Record("Game over hides wall preview", !p2.ghostWall.activeSelf);
        int count = GameRecords.Load().Count;
        gm.EndGame("Player 2", "시간 초과");
        Record("First result retained and record written once", gm.winnerName == "Player 1" && GameRecords.Load().Count == count);
        yield return Capture("surrender.png");

        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance;
        p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        Record("Restart resets game state", !gm.IsGameEnded && !gm.isPaused && Time.timeScale == 1 && p1.remainingWalls == 10 && p2.remainingWalls == 10);
        // Alternate both players using the same validated game action implementation as the AI.
        // P2 sidesteps while P1 advances eight rows to a real goal victory.
        for (int row = 0; row < 8; row++)
        {
            var board = (QuoridorBoard)Call(p1, "BuildBoardFromScene", p2);
            Record("P1 legal advance " + (row + 1), (bool)Call(p1, "ExecuteBoardAction", board, 0, 0));
            yield return new WaitForSeconds(.5f);
            if (gm.IsGameEnded) break;
            board = (QuoridorBoard)Call(p2, "BuildBoardFromScene", p1);
            Record("P2 alternating side move " + (row + 1), (bool)Call(p2, "ExecuteBoardAction", board, 1, row % 2 == 0 ? 2 : 3));
            yield return new WaitForSeconds(.5f);
        }
        Record("Goal win and final animation complete", gm.IsGameEnded && gm.winnerName == "Player 1" && Mathf.Abs(p1.transform.position.z - 48) < .05f);
        yield return Capture("goal-result.png");
        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance;
        gm.p1Timer = .02f;
        yield return new WaitForSeconds(.2f);
        Record("P1 timeout awards P2", gm.IsGameEnded && gm.winnerName == "Player 2" && gm.p1Timer == 0);
        yield return Capture("timeout-result.png");
        GameSettings.FirstPlayer = 2;
        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance;
        p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        Record("Player 2 first-player setting applied", gm.currentTurn == GameManager.TurnState.Player2);
        for (int row = 0; row < 8; row++)
        {
            var board = (QuoridorBoard)Call(p2, "BuildBoardFromScene", p1);
            Record("P2 legal advance " + (row + 1), (bool)Call(p2, "ExecuteBoardAction", board, 1, 1));
            yield return new WaitForSeconds(.5f);
            if (gm.IsGameEnded) break;
            board = (QuoridorBoard)Call(p1, "BuildBoardFromScene", p2);
            Record("P1 alternating side move " + (row + 1), (bool)Call(p1, "ExecuteBoardAction", board, 0, row % 2 == 0 ? 2 : 3));
            yield return new WaitForSeconds(.5f);
        }
        Record("P2 goal win and final animation complete", gm.IsGameEnded && gm.winnerName == "Player 2" && Mathf.Abs(p2.transform.position.z + 48) < .05f);
        yield return Capture("p2-goal-result.png");
        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance;
        gm.p2Timer = .02f;
        yield return new WaitForSeconds(.2f);
        Record("P2 timeout awards P1", gm.IsGameEnded && gm.winnerName == "Player 1" && gm.p2Timer == 0);
        gm.GoToMainMenu();
        yield return null;
        yield return new WaitForSeconds(.4f);
        Record("Return to main menu restores time", SceneManager.GetActiveScene().name == "MainUI" && Time.timeScale == 1);
        yield return Capture("main.png");
        bool buttonsVisible = true;
        foreach (var button in FindObjectsOfType<Button>())
        {
            var corners = new Vector3[4];
            button.GetComponent<RectTransform>().GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                Vector2 point = RectTransformUtility.WorldToScreenPoint(null, corner);
                if (point.x < -.5f || point.x > Screen.width + .5f || point.y < -.5f || point.y > Screen.height + .5f) buttonsVisible = false;
            }
        }
        Record("Main menu buttons fit the window", buttonsVisible);
        var main = FindObjectOfType<MainMenuManager>();
        GameSettings.Difficulty = GameSettings.AIDifficulty.Hard;
        main.OnClickSetting();
        yield return null;
        var settings = FindObjectOfType<SettingsPanel>();
        Record("Main settings opens", settings != null && settings.isActiveAndEnabled);
        if (settings != null)
        {
            Record("Settings shows saved first player", settings.firstPlayer2Toggle.isOn && !settings.firstPlayer1Toggle.isOn,
                "saved=" + GameSettings.FirstPlayer + ", P1=" + settings.firstPlayer1Toggle.isOn + ", P2=" + settings.firstPlayer2Toggle.isOn);
            Record("Settings shows saved difficulty", settings.hardToggle.isOn && !settings.normalToggle.isOn && !settings.beginnerToggle.isOn);
            settings.playTimeInput.text = "999";
            Call(settings, "OnPlayTimeEndEdit", "999");
            Record("Settings clamps time to 60 minutes", settings.playTimeInput.text == "60");
            settings.playTimeInput.text = "0";
            Call(settings, "OnPlayTimeEndEdit", "0");
            Record("Settings clamps time to 1 minute", settings.playTimeInput.text == "1");
            yield return Capture("main-settings.png");
            settings.Close();
            Record("Closing settings preserves selected values", GameSettings.FirstPlayer == 2 && GameSettings.Difficulty == GameSettings.AIDifficulty.Hard);
            Record("Settings closes and releases blocker", !settings.gameObject.activeSelf && (settings.blocker == null || !settings.blocker.activeSelf));
        }
        main.OnClickRecord();
        yield return null;
        yield return new WaitForSeconds(.3f);
        var records = FindObjectOfType<RecordUIManager>();
        Record("Records screen shows completed games", records != null && records.rowParent != null && records.rowParent.childCount > 1);
        yield return Capture("records.png");
        records.OnClickBack();
        yield return null;
        yield return new WaitForSeconds(.2f);
        FindObjectOfType<MainMenuManager>().OnClickRule();
        yield return null;
        yield return new WaitForSeconds(.2f);
        var rules = FindObjectOfType<RuleUIManager>();
        rules.NextPage(); rules.NextPage(); rules.NextPage(); rules.NextPage();
        Record("Rule page navigation clamps at final page", !rules.rightButton.interactable && rules.leftButton.interactable);
        yield return Capture("rules.png");
    }

    IEnumerator CheckRequestedFeatures()
    {
        yield return SceneManager.LoadSceneAsync("SampleScene");
        yield return new WaitForSeconds(.4f);
        var gm = GameManager.Instance;
        var p1 = gm.player1.GetComponent<PlayerMovement>();
        var p2 = gm.player2.GetComponent<PlayerMovement>();
        var hints = gm.GetComponent<QuoridorMoveHints>();
        Record("First player 1 starts and has three legal destinations", gm.currentTurn == GameManager.TurnState.Player1 && p1.GetLegalMoves().Count == 3);
        Record("Visible markers match legal destinations", hints.VisibleCount == p1.GetLegalMoves().Count);
        bool markerSizeValid = true;
        foreach (var renderer in hints.GetComponentsInChildren<MeshRenderer>())
            markerSizeValid &= renderer.bounds.size.x <= 10f && renderer.bounds.size.z <= 10f;
        Record("Move markers fit within single tiles", markerSizeValid);
        yield return Capture("move-hints.png");
        CheckCameraBounds(gm, "initial");
        Record("Off-board move rejected", !p1.TryMoveToCell(-1, 0));
        Record("Inactive player cannot move", !p2.TryMoveToCell(4, 7));
        Record("Highlighted destination is playable", p1.TryMoveToCell(4, 1));
        Record("Old player cannot move twice", !p1.TryMoveToCell(4, 2));
        yield return new WaitForSeconds(.5f);
        Record("P2 has matching move markers", hints.VisibleCount == p2.GetLegalMoves().Count);
        Record("P2 highlighted destination is playable", p2.TryMoveToCell(4, 7));
        yield return new WaitForSeconds(.5f);

        Call(p1, "ToggleMode");
        p1.ghostWall.transform.position = new Vector3(6, .5f, -30);
        p1.ghostWall.transform.rotation = Quaternion.Euler(90, 90, 0);
        Vector3 draftPosition = p1.ghostWall.transform.position;
        Quaternion draftRotation = p1.ghostWall.transform.rotation;
        yield return null;
        Record("Wall mode hides move markers", hints.VisibleCount == 0);
        p1.CancelWallPreview();
        yield return null;
        Record("Cancelled preview remains visible without spending a turn or wall", p1.ghostWall.activeSelf && !p1.IsWallMode && p1.remainingWalls == 10 && gm.currentTurn == GameManager.TurnState.Player1);
        Record("Parked preview has no active colliders", p1.ghostWall.GetComponentsInChildren<Collider>().Length == 0);
        Record("Cancelling preview restores move markers", hints.VisibleCount == p1.GetLegalMoves().Count);
        yield return Capture("parked-wall.png");
        Call(p1, "ToggleMode");
        Record("Tab restores draft position and rotation", p1.ghostWall.transform.position == draftPosition && Quaternion.Angle(p1.ghostWall.transform.rotation, draftRotation) < .01f);
        Call(p1, "ToggleMode");
        Record("Tab cancels while preserving preview", !p1.IsWallMode && p1.ghostWall.activeSelf);
        Record("Parked draft does not block legal movement", p1.TryMoveToCell(4, 2));
        yield return new WaitForSeconds(.5f);
        p2.TryMoveToCell(4, 6);
        yield return new WaitForSeconds(.5f);
        Call(p1, "ToggleMode");
        Record("Draft survives both players taking turns", p1.ghostWall.transform.position == draftPosition && Quaternion.Angle(p1.ghostWall.transform.rotation, draftRotation) < .01f);
        Call(p1, "PlaceWall");
        Record("Restored draft places exactly one wall", p1.remainingWalls == 9 && !p1.ghostWall.activeSelf && gm.currentTurn == GameManager.TurnState.Player2);

        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance; p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        PositionPawn(p1, 4, 3); PositionPawn(p2, 4, 4);
        var moves = p1.GetLegalMoves();
        Record("Hints include legal straight jump and exclude occupied cell", moves.Exists(m => m.x == 4 && m.y == 5) && !moves.Exists(m => m.x == 4 && m.y == 4));
        Record("Straight jump destination is playable", p1.TryMoveToCell(4, 5));
        yield return new WaitForSeconds(.9f);
        gm.RestartGame();
        yield return null;
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance; p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        PositionPawn(p1, 4, 3); PositionPawn(p2, 4, 4);
        var wall = Instantiate(p1.wallPrefab, new Vector3(QuoridorBoard.WallIndexToWorld(4), .5f, QuoridorBoard.WallIndexToWorld(4)), Quaternion.Euler(90, 90, 0));
        QuoridorWallRegistry.Register(wall.transform);
        Physics.SyncTransforms();
        moves = p1.GetLegalMoves();
        Record("Blocked jump shows both legal diagonals", moves.Exists(m => m.x == 3 && m.y == 4) && moves.Exists(m => m.x == 5 && m.y == 4) && !moves.Exists(m => m.x == 4 && m.y == 5));
        yield return null;
        yield return Capture("diagonal-hints.png");
        Record("Blocked jump cannot be selected", !p1.TryMoveToCell(4, 5));
        Record("Highlighted diagonal is playable", p1.TryMoveToCell(3, 4));
        yield return new WaitForSeconds(.6f);
        int width = Screen.width, height = Screen.height;
        foreach (Vector2Int size in new[] { new Vector2Int(800, 600), new Vector2Int(1920, 1080), new Vector2Int(1024, 768), new Vector2Int(2560, 1600) })
        {
            Screen.SetResolution(size.x, size.y, false);
            yield return new WaitForSecondsRealtime(.4f);
            CheckCameraBounds(gm, size.x + "x" + size.y);
            yield return Capture("board-" + size.x + "x" + size.y + ".png");
        }
        GameManager.SelectMode = GameManager.GameMode.PVE;
        SceneManager.LoadScene("SampleScene");
        yield return null;
        yield return new WaitForSecondsRealtime(.4f);
        gm = GameManager.Instance;
        Record("PVE uses one full-width camera", gm.gameMode == GameManager.GameMode.PVE && !gm.cameraP2.gameObject.activeSelf && gm.cameraP1.rect.width == 1f);
        CheckCameraBounds(gm, "PVE native");
        yield return Capture("board-pve.png");
        GameManager.SelectMode = GameManager.GameMode.PVP;
        Screen.SetResolution(width, height, false);
        yield return new WaitForSecondsRealtime(.3f);
    }

    static void PositionPawn(PlayerMovement player, int x, int y)
    {
        Vector3 position = new Vector3(QuoridorBoard.CellToWorld(x), player.transform.position.y, QuoridorBoard.CellToWorld(y));
        player.transform.position = position;
        typeof(PlayerMovement).GetField("targetPosition", Flags).SetValue(player, position);
        Physics.SyncTransforms();
    }

    void CheckCameraBounds(GameManager gm, string label)
    {
        Bounds bounds = gm.GetBoardViewBounds();
        foreach (var camera in new[] { gm.cameraP1, gm.cameraP2 })
        {
            if (!camera.gameObject.activeInHierarchy) continue;
            bool inside = true;
            Vector2 low = Vector2.one, high = Vector2.zero;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 v = camera.WorldToViewportPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z)));
                low = Vector2.Min(low, v); high = Vector2.Max(high, v);
                inside &= v.z > 0 && v.x >= .029f && v.x <= .971f && v.y >= .069f && v.y <= .881f;
            }
            Record("Full board and racks visible " + camera.name + " " + label, inside);
            Vector3 origin = camera.WorldToScreenPoint(Vector3.zero);
            Vector3 across = camera.WorldToScreenPoint(Vector3.right * 12) - origin;
            Vector3 along = camera.WorldToScreenPoint(Vector3.forward * 12) - origin;
            Record("Oblique view without sideways tilt or perspective distortion " + camera.name + " " + label,
                camera.orthographic && Mathf.Abs(across.y) < .01f && Mathf.Abs(along.x) < .01f
                && Mathf.Abs(((Vector2)along).magnitude / ((Vector2)across).magnitude - Mathf.Sin(55f * Mathf.Deg2Rad)) < .001f);
            float fillY = high.y - low.y;
            float fillX = high.x - low.x;
            Record("Board fills available space " + camera.name + " " + label,
                fillY >= .809f || fillX >= .939f);
        }
    }

    IEnumerator Capture(string file)
    {
        yield return new WaitForEndOfFrame();
        var texture = ScreenCapture.CaptureScreenshotAsTexture();
        File.WriteAllBytes(Path.Combine(output, file), texture.EncodeToPNG());
        Destroy(texture);
    }

    static object Call(object target, string method, params object[] args)
    {
        return target.GetType().GetMethod(method, Flags).Invoke(target, args);
    }

    void Record(string name, bool passed, string detail = "")
    {
        results.checks.Add(new Check { name = name, passed = passed, detail = detail });
        Debug.Log("QA_" + (passed ? "PASS" : "FAIL") + ": " + name + " " + detail);
    }

    void RestorePreferences()
    {
        if (!saved) return;
        GameSettings.FirstPlayer = previousFirst;
        GameSettings.PlayTimeMinutes = previousTime;
        GameSettings.Difficulty = previousDifficulty;
        if (hadRecords) PlayerPrefs.SetString("GameRecords", previousRecords);
        else PlayerPrefs.DeleteKey("GameRecords");
        PlayerPrefs.Save();
        saved = false;
    }

    void OnDestroy() { RestorePreferences(); }
}
#endif
