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
        yield return CheckWallPlacement();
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
        p1.ghostWall.transform.position = new Vector3(-54, 8.5f, -66);
        Record("Stock/outside wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(600, 8.5f, 600);
        Record("Far outside wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(0, 8.5f, 0);
        Record("Off-grid wall position rejected", !(bool)Call(p1, "IsValidPosition"));
        p1.ghostWall.transform.position = new Vector3(-42, 8.5f, -42);
        p1.ghostWall.transform.rotation = Quaternion.Euler(90, 0, 0);
        Physics.SyncTransforms();
        Record("Legal wall accepted", (bool)Call(p1, "IsValidPosition"));
        Call(p1, "PlaceWall");
        bool groundedPlaced=true;
        foreach(var wallTransform in QuoridorWallRegistry.GetWalls())
            if(wallTransform!=null)groundedPlaced &= Mathf.Abs(wallTransform.GetComponentInChildren<Renderer>().bounds.min.y+.5f)<.02f;
        Record("Placed walls do not penetrate board base",groundedPlaced);
        Record("Wall spends one stock and ends turn", p1.remainingWalls == 9 && gm.currentTurn == GameManager.TurnState.Player2);
        yield return null;
        Call(p2, "ToggleMode");
        p2.ghostWall.transform.position = new Vector3(-42, 8.5f, -42);
        p2.ghostWall.transform.rotation = Quaternion.Euler(90, 0, 0);
        Physics.SyncTransforms();
        Record("Overlapping wall rejected", !(bool)Call(p2, "IsValidPosition"));
        p2.ghostWall.transform.position = new Vector3(-42, 8.5f, -30);
        Record("Half-overlapping wall rejected", !(bool)Call(p2, "IsValidPosition"));
        p2.ghostWall.transform.position = new Vector3(-42, 8.5f, -42);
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
        RectTransform quitRect=null,ruleRect=null;
        foreach(var button in FindObjectsOfType<Button>())
            for(int i=0;i<button.onClick.GetPersistentEventCount();i++)
            {
                string method=button.onClick.GetPersistentMethodName(i);
                if(method=="OnClickQuit")quitRect=(RectTransform)button.transform;
                if(method=="OnClickRule")ruleRect=(RectTransform)button.transform;
            }
        Record("Quit matches menu button width and alignment",quitRect!=null && ruleRect!=null && Vector2.Distance(quitRect.sizeDelta,ruleRect.sizeDelta)<.01f && Mathf.Abs(quitRect.anchoredPosition.x-ruleRect.anchoredPosition.x)<.01f);
        var main = FindObjectOfType<MainMenuManager>();
        GameSettings.Difficulty = GameSettings.AIDifficulty.Hard;
        main.GetComponent<BlockMenuDesignGallery>().InvokeMenuAction(0);
        yield return null;
        var settings = FindObjectOfType<SettingsPanel>();
        Record("PVE opens settings before entering match", settings != null && settings.isActiveAndEnabled && SceneManager.GetActiveScene().name == "MainUI");
        Record("PVE includes AI difficulty", settings.difficultyRoot.activeSelf);
        Record("Board-themed settings layout is installed", settings.GetComponent<BoardSettingsStyle>() != null && settings.firstPlayer1Toggle.transform.parent == settings.transform);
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
            settings.playTimeInput.text = "5";
            settings.transform.Find("MoreTime").GetComponent<Button>().onClick.Invoke();
            Record("Time plus button increments minutes", settings.playTimeInput.text == "6");
            settings.transform.Find("LessTime").GetComponent<Button>().onClick.Invoke();
            Record("Time minus button decrements minutes", settings.playTimeInput.text == "5");
            yield return null;
            Record("PVE settings uses full centered layout", ((RectTransform)settings.transform).sizeDelta == new Vector2(760,720) && ((RectTransform)settings.transform).anchoredPosition == Vector2.zero);
            Record("PVE AI choice maps to player 2 on the left", settings.firstPlayer2Toggle.GetComponentInChildren<Text>().text == "AI" && ((RectTransform)settings.firstPlayer2Toggle.transform).anchoredPosition.x == 48);
            Record("PVE user choice maps to player 1 on the right", ((RectTransform)settings.firstPlayer1Toggle.transform).anchoredPosition.x == 388);
            Record("Time input is visible above panel background", settings.playTimeInput.textComponent.isActiveAndEnabled && settings.playTimeInput.transform.GetSiblingIndex() > settings.transform.Find("Panel").GetSiblingIndex() && settings.playTimeInput.textComponent.rectTransform.rect.height > 0);
            yield return Capture("main-settings.png");
            settings.Close();
            Record("Closing settings preserves selected values", GameSettings.FirstPlayer == 2 && GameSettings.Difficulty == GameSettings.AIDifficulty.Hard);
            Record("Settings closes and releases blocker", !settings.gameObject.activeSelf && (settings.blocker == null || !settings.blocker.activeSelf));
        }
        main.GetComponent<BlockMenuDesignGallery>().InvokeMenuAction(1);
        yield return null;
        settings = FindObjectOfType<SettingsPanel>();
        Record("PVP opens settings without AI difficulty", settings != null && !settings.difficultyRoot.activeSelf && SceneManager.GetActiveScene().name == "MainUI");
        yield return null;
        Record("PVP settings removes the empty difficulty row", ((RectTransform)settings.transform).sizeDelta == new Vector2(760,560));
        yield return Capture("pvp-start-settings.png");
        settings.Close();
        Record("PVP settings preserves PVE difficulty", GameSettings.Difficulty == GameSettings.AIDifficulty.Hard);
        main.GetComponent<BlockMenuDesignGallery>().InvokeMenuAction(1);
        settings.StartMatch();
        yield return null;
        yield return new WaitForSeconds(.4f);
        Record("Start button launches configured PVP match", GameManager.Instance != null && GameManager.Instance.gameMode == GameManager.GameMode.PVP);
        SceneManager.LoadScene("MainUI");
        yield return null;
        yield return new WaitForSeconds(.3f);
        main = FindObjectOfType<MainMenuManager>();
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

    IEnumerator CheckWallPlacement()
    {
        yield return SceneManager.LoadSceneAsync("SampleScene");
        yield return new WaitForSeconds(.3f);
        var gm = GameManager.Instance;
        var p1 = gm.player1.GetComponent<PlayerMovement>();
        var p2 = gm.player2.GetComponent<PlayerMovement>();
        Call(p1, "ToggleMode");
        Record("Wall draft begins inside board beside pawn", (bool)Call(p1, "IsValidPosition") &&
            Mathf.Abs(p1.ghostWall.transform.position.z - p1.LogicalPosition.z) <= 6.01f);
        var input = GameInput.UseReplay();
        Vector3 keyStart = p1.ghostWall.transform.position;
        Quaternion keyRotation = p1.ghostWall.transform.rotation;
        input.Feed(KeyCode.D, 1);
        yield return null; yield return null;
        Record("Directional key moves wall one cell without rotating", input.Consumed &&
            Vector3.Distance(p1.ghostWall.transform.position, keyStart + Vector3.right*12)<.01f &&
            Quaternion.Angle(keyRotation,p1.ghostWall.transform.rotation)<.01f);
        Vector3 rotateStart = p1.ghostWall.transform.position;
        input.Feed(KeyCode.R, 1);
        yield return null; yield return null;
        Record("R input rotates wall in place", input.Consumed &&
            Vector3.Distance(rotateStart,p1.ghostWall.transform.position)<.01f &&
            Quaternion.Angle(keyRotation,p1.ghostWall.transform.rotation)>89f);
        GameInput.UseKeyboard();
        bool allPositions = true, allBounds = true;
        for (int orientation = 0; orientation < 2; orientation++)
        for (int y = 0; y < 8; y++)
        for (int x = 0; x < 8; x++)
        {
            p1.ghostWall.transform.SetPositionAndRotation(new Vector3(QuoridorBoard.WallIndexToWorld(x), 5, QuoridorBoard.WallIndexToWorld(y)),
                Quaternion.Euler(90, orientation * 90, 0));
            allPositions &= (bool)Call(p1, "IsValidPosition");
            Bounds bounds = p1.ghostWall.GetComponentInChildren<Renderer>().bounds;
            allBounds &= bounds.min.x >= -53.02f && bounds.max.x <= 53.02f && bounds.min.z >= -53.02f && bounds.max.z <= 53.02f;
            Vector3 before = p1.ghostWall.transform.position;
            Call(p1, "RotateWallPreview"); Call(p1, "RotateWallPreview");
            allPositions &= Vector3.Distance(before, p1.ghostWall.transform.position) < .01f;
        }
        Record("All 128 empty-board wall slots valid and double rotation stable", allPositions);
        Record("Both orientations stay within tile footprint at every edge", allBounds);
        foreach (Vector3 direction in new[] { Vector3.left, Vector3.forward, Vector3.right, Vector3.back })
        {
            for (int i = 0; i < 20; i++) Call(p1, "MoveWallPreview", direction);
            Vector3 edge = p1.ghostWall.transform.position;
            Call(p1, "MoveWallPreview", direction);
            Record("Repeated movement clamps at board edge " + direction, edge == p1.ghostWall.transform.position &&
                Mathf.Abs(edge.x) <= 42.01f && Mathf.Abs(edge.z) <= 42.01f);
        }
        Call(p1, "ClearWallDraft");
        // Sixteen real, alternating placements, with one open passage on each wall row.
        bool placed = true, matching = true;
        foreach (int row in new[] { 0, 1, 6, 7 })
        for (int x = 0; x < 8; x += 2)
        {
            var player = gm.currentTurn == GameManager.TurnState.Player1 ? p1 : p2;
            Call(player, "ToggleMode");
            player.ghostWall.transform.SetPositionAndRotation(new Vector3(QuoridorBoard.WallIndexToWorld(x), 5, QuoridorBoard.WallIndexToWorld(row)), Quaternion.Euler(90,90,0));
            PlayerMovement.GroundWall(player.ghostWall.transform);
            Bounds preview = player.ghostWall.GetComponentInChildren<Renderer>().bounds;
            int stock = player.remainingWalls;
            Call(player, "PlaceWall");
            placed &= player.remainingWalls == stock - 1;
            var walls = QuoridorWallRegistry.GetWalls();
            Bounds actual = walls[walls.Count-1].GetComponentInChildren<Renderer>().bounds;
            matching &= Vector3.Distance(preview.center, actual.center)<.01f && Vector3.Distance(preview.size, actual.size)<.01f;
            yield return null;
        }
        Record("Sixteen adjacent front/back walls can be installed", placed && p1.remainingWalls == 2 && p2.remainingWalls == 2);
        Record("Every installed wall matches preview bounds exactly", matching);
        var board = p1.BuildBoardSnapshot();
        bool routes = true;
        foreach (int row in new[] { 0, 1, 6, 7 })
        {
            for (int x = 0; x < 8; x++) routes &= !board.CanStep(x, row, 0);
            routes &= board.CanStep(8, row, 0);
        }
        Record("Front/back wall rows block eight crossings and leave the ninth open", routes);
        Record("Blocked advance is rejected", !p1.TryMoveToCell(4,1));
        yield return Capture("walls-front-pvp.png");
        gm.cameraP1.rect = new Rect(0,0,1,1); gm.cameraP2.gameObject.SetActive(false);
        typeof(GameManager).GetField("viewportWidth",Flags).SetValue(gm,-1);
        yield return null;
        yield return Capture("walls-front-full.png");
        gm.cameraP1.gameObject.SetActive(false); gm.cameraP2.gameObject.SetActive(true); gm.cameraP2.rect = new Rect(0,0,1,1);
        typeof(GameManager).GetField("viewportWidth",Flags).SetValue(gm,-1);
        yield return null;
        yield return Capture("walls-front-p2-full.png");

        yield return SceneManager.LoadSceneAsync("SampleScene");
        yield return new WaitForSeconds(.3f);
        gm = GameManager.Instance;
        p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        bool sideWalls = true;
        foreach (int column in new[] { 0, 7 })
        for (int row = 0; row < 8; row += 2)
        {
            var player = gm.currentTurn == GameManager.TurnState.Player1 ? p1 : p2;
            sideWalls &= player.ApplyNetworkAction(QuoridorBoard.EncodeWall(false,column,row));
            yield return null;
        }
        board = p1.BuildBoardSnapshot();
        bool sideRoutes = true;
        foreach (int column in new[] { 0, 7 })
        {
            for (int row = 0; row < 8; row++) sideRoutes &= !board.CanStep(column,row,2);
            sideRoutes &= board.CanStep(column,8,2);
        }
        Record("Eight end-to-end vertical walls block correct crossings with a gap", sideWalls && sideRoutes);
        Call(p1,"ToggleMode");
        p1.ghostWall.transform.SetPositionAndRotation(new Vector3(QuoridorBoard.WallIndexToWorld(1),5,QuoridorBoard.WallIndexToWorld(0)),Quaternion.Euler(90,90,0));
        Record("Perpendicular wall touching an endpoint is legal", (bool)Call(p1,"IsValidPosition") && !(bool)Call(p1,"DoesWallBlockPath"));
        Call(p1,"PlaceWall");
        yield return Capture("walls-vertical-junction.png");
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
        var arrowMaterial = typeof(QuoridorMoveHints).GetField("material", Flags).GetValue(hints) as Material;
        Record("Move arrows are translucent", arrowMaterial != null && arrowMaterial.color.a > .15f && arrowMaterial.color.a <= .32f);
        var arrowMesh = typeof(QuoridorMoveHints).GetField("arrow", Flags).GetValue(hints) as Mesh;
        Record("Rounded arrows have shallow bevels", arrowMesh != null && arrowMesh.vertexCount > 30 && arrowMesh.bounds.size.y > .2f && arrowMesh.bounds.size.y < .6f);

        var markerList = typeof(QuoridorMoveHints).GetField("markers", Flags).GetValue(hints) as System.Collections.Generic.List<GameObject>;
        float low=float.MaxValue, high=float.MinValue;
        Vector3 startPosition=markerList[0].transform.position;
        bool stableCell=true;
        for(int frame=0;frame<16;frame++)
        {
            yield return new WaitForSeconds(.1f);
            var position=markerList[0].transform.position;
            low=Mathf.Min(low,position.y);high=Mathf.Max(high,position.y);
            stableCell &= Mathf.Abs(position.x-startPosition.x)<.01f && Mathf.Abs(position.z-startPosition.z)<.01f;
            yield return Capture("hover-"+frame.ToString("00")+".png");
        }
        Record("Arrows visibly hover above their destination without drifting", high-low>1.2f && low>1.7f && stableCell);
        Color top=arrowMesh.colors[arrowMesh.vertexCount-1];
        Record("Arrow surface is light neutral gray", Mathf.Abs(top.r-top.b)<.04f && top.r>.9f);
        CheckPrivateHints(hints,gm,1);
        yield return Capture("move-hints.png");
        CheckCameraBounds(gm, "initial");
        Record("Off-board move rejected", !p1.TryMoveToCell(-1, 0));
        Record("Inactive player cannot move", !p2.TryMoveToCell(4, 7));
        Record("Highlighted destination is playable", p1.TryMoveToCell(4, 1));
        Record("Old player cannot move twice", !p1.TryMoveToCell(4, 2));
        yield return new WaitForSeconds(.5f);
        Record("P2 has matching move markers", hints.VisibleCount == p2.GetLegalMoves().Count);
        CheckPrivateHints(hints,gm,2);
        yield return Capture("p2-private-arrows.png");
        Record("P2 highlighted destination is playable", p2.TryMoveToCell(4, 7));
        yield return new WaitForSeconds(.5f);

        Call(p1, "ToggleMode");
        Vector3 stockOrigin = p1.ghostWall.transform.position;
        bool stocksGrounded=true;
        foreach(var stock in (System.Collections.Generic.List<GameObject>)typeof(PlayerMovement).GetField("stockWalls",Flags).GetValue(p1))
            stocksGrounded &= Mathf.Abs(stock.GetComponentInChildren<Renderer>().bounds.min.y + .5f)<.02f;
        Record("All stock walls stand on the board surface",stocksGrounded);
        Record("Preview bottom sits on board surface",Mathf.Abs(p1.ghostWall.GetComponentInChildren<Renderer>().bounds.min.y + .5f)<.02f);
        // The preview is picked up from the leftmost stock wall and enters the board grid on its first move.
        float leftmostX=float.PositiveInfinity, rackZ=0;
        foreach(var stock in (System.Collections.Generic.List<GameObject>)typeof(PlayerMovement).GetField("stockWalls",Flags).GetValue(p1))
            if(stock.transform.position.x<leftmostX){leftmostX=stock.transform.position.x;rackZ=stock.transform.position.z;}
        Record("New preview starts at the leftmost stock wall", Mathf.Abs(stockOrigin.x-leftmostX)<.01f && Mathf.Abs(stockOrigin.z-rackZ)<.01f);
        Call(p1, "MoveWallPreview", Vector3.forward);
        Record("First move brings the preview onto the board grid", (bool)Call(p1, "IsValidPosition"));
        Vector3 gridOrigin = p1.ghostWall.transform.position;
        Call(p1, "MoveWallPreview", Vector3.forward);
        Record("Preview moves straight forward without rotating", Vector3.Distance(p1.ghostWall.transform.position, gridOrigin + Vector3.forward * p1.moveDistance) < .01f);

        Record("Owner sees preview and opponent cannot", (gm.cameraP1.cullingMask & (1 << p1.ghostWall.layer)) != 0 && (gm.cameraP2.cullingMask & (1 << p1.ghostWall.layer)) == 0);
        Record("P2 preview is also private", (gm.cameraP2.cullingMask & (1 << p2.ghostWall.layer)) != 0 && (gm.cameraP1.cullingMask & (1 << p2.ghostWall.layer)) == 0);
        p1.ghostWall.transform.position = new Vector3(6, 8.5f, -30);
        p1.ghostWall.transform.rotation = Quaternion.Euler(90, 90, 0);
        PlayerMovement.GroundWall(p1.ghostWall.transform);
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
        Record("Invalid move does not discard parked draft", !p1.TryMoveToCell(-1, 0) && p1.ghostWall.activeSelf);
        Record("Parked draft does not block legal movement", p1.TryMoveToCell(4, 2));
        Record("Accepted pawn move hides parked preview immediately", !p1.ghostWall.activeSelf);
        yield return new WaitForSeconds(.5f);
        p2.TryMoveToCell(4, 6);
        yield return new WaitForSeconds(.5f);
        Call(p1, "ToggleMode");
        Record("Pawn move clears draft and next Tab starts from the stock rack", p1.ghostWall.transform.position != draftPosition && Mathf.Abs(p1.ghostWall.transform.position.z)>54f);
        p1.ghostWall.transform.SetPositionAndRotation(draftPosition,draftRotation);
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
        var wall = Instantiate(p1.wallPrefab, new Vector3(QuoridorBoard.WallIndexToWorld(4), 8.5f, QuoridorBoard.WallIndexToWorld(4)), Quaternion.Euler(90, 90, 0));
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
        gm.RestartGame();
        yield return null;
        yield return new WaitForSecondsRealtime(.3f);
        gm = GameManager.Instance; p1 = gm.player1.GetComponent<PlayerMovement>(); p2 = gm.player2.GetComponent<PlayerMovement>();
        PositionPawn(p1, 0, 0);
        var barrier = Instantiate(p1.wallPrefab, new Vector3(QuoridorBoard.WallIndexToWorld(1), 8.5f, QuoridorBoard.WallIndexToWorld(0)), Quaternion.Euler(90, 0, 0));
        QuoridorWallRegistry.Register(barrier.transform);
        Call(p1, "ToggleMode");
        p1.ghostWall.transform.SetPositionAndRotation(new Vector3(QuoridorBoard.WallIndexToWorld(0), 8.5f, QuoridorBoard.WallIndexToWorld(1)), Quaternion.Euler(90,90,0));
        Record("Private preview still rejects walls that seal a player path", (bool)Call(p1,"DoesWallBlockPath"));
        Call(p1,"PlaceWall");
        Record("Path-blocking wall does not consume stock or turn", p1.remainingWalls == 10 && gm.currentTurn == GameManager.TurnState.Player1);
        p1.CancelWallPreview();
        gm.currentTurn = GameManager.TurnState.Player2;
        Call(p2,"ToggleMode");
        Vector3 p2Stock = p2.ghostWall.transform.position;
        Record("P2 preview begins on board next to its pawn", Mathf.Abs(p2Stock.x-p2.LogicalPosition.x)<=6.01f && Mathf.Abs(p2Stock.z-p2.LogicalPosition.z)<=6.01f);
        Call(p2,"MoveWallPreview",Vector3.back);
        Record("P2 preview moves in mirrored viewing direction", Vector3.Distance(p2.ghostWall.transform.position, p2Stock + Vector3.back * p2.moveDistance) < .01f);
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

    void CheckPrivateHints(QuoridorMoveHints hints,GameManager gm,int owner)
    {
        bool privateOnly=true;
        var own=owner==1?gm.cameraP1:gm.cameraP2;
        var other=owner==1?gm.cameraP2:gm.cameraP1;
        foreach(var renderer in hints.GetComponentsInChildren<MeshRenderer>())
        {
            int mask=1<<renderer.gameObject.layer;
            privateOnly &= (own.cullingMask&mask)!=0 && (other.cullingMask&mask)==0;
        }
        Record("Only active player's camera sees arrows and shadows P"+owner,privateOnly && hints.VisibleCount>0);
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
                && Mathf.Abs(((Vector2)along).magnitude / ((Vector2)across).magnitude - Mathf.Sin(48f * Mathf.Deg2Rad)) < .001f);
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
