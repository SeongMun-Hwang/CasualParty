using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.SceneManagement;
using System.IO;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Text;
using UnityEngine.UI;
using Board = GridManager_2D.SaveData_2D;
using Piece = BlockSpawner_2D.BlockSaveData_2D;
using ArgumentException = System.ArgumentException;
using InvalidOperationException = System.InvalidOperationException;
using DateTime = System.DateTime;
using Exception = System.Exception;
using UnauthorizedAccessException = System.UnauthorizedAccessException;
#endif


public class BlockdokuAutoTester : MonoBehaviour
{
    public static BlockdokuAutoTester Instance { get; private set; }

    [Header("Test Settings")]
    public int targetRuns = 100;
    public float moveDelay = 0.05f; 
    public bool useSmartAI = true;
    public float comboWeight = 500f; 

    [Header("Current Status")]
    public bool isTesting = false;
    public int currentRun = 0;
    public int lastScore = 0;
    public float averageScore = 0;
    private long totalScoreSum = 0;
    private Dictionary<string, int> remainingBlockCounts = new Dictionary<string, int>();

    private Coroutine testCoroutine;
    private bool adsBeforeTest;

    void Awake()
    {
        // Keep running even if Unity window loses focus
        Application.runInBackground = true;

        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
            return;
        }
    }

    public void StartTest()
    {
        if (isTesting) return;
        isTesting = true;
        currentRun = 0;
        totalScoreSum = 0;
        averageScore = 0;

        remainingBlockCounts.Clear();
        if (BlockSpawner_2D.Instance != null)
        {
            foreach (var block in BlockSpawner_2D.Instance.AllPossibleBlocks)
            {
                if (block != null && !remainingBlockCounts.ContainsKey(block.name))
                {
                    remainingBlockCounts[block.name] = 0;
                }
            }
        }

        if (AdManager.Instance != null)
        {
            adsBeforeTest = AdManager.Instance.EnableAds;
            AdManager.Instance.EnableAds = false;
        }
        testCoroutine = StartCoroutine(AutoPlayRoutine());
    }

    public void StopTest()
    {
        isTesting = false;
        if (testCoroutine != null)
        {
            StopCoroutine(testCoroutine);
            testCoroutine = null;
        }
        if (AdManager.Instance != null) AdManager.Instance.EnableAds = adsBeforeTest;
    }

    public void ExportToCSV()
    {
        // Get the parent directory of Assets (the Project Root)
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string fileName = "TestingResults.csv";
        string path = Path.Combine(projectRoot, fileName);

        try
        {
            bool fileExists = File.Exists(path);

            // Open in 'append' mode (true)
            using (StreamWriter sw = new StreamWriter(path, true))
            {
                sw.WriteLine("");
                sw.WriteLine($"--- Test Session Exported at: {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} ---");
                
                sw.WriteLine($"TOTAL RUNS,{currentRun}");
                sw.WriteLine($"AVERAGE SCORE,{averageScore:F1}");
                sw.WriteLine("");

                // Block Remaining Analysis
                if (remainingBlockCounts.Count > 0)
                {
                    sw.WriteLine("Remaining Blocks Frequency Analysis:");
                    
                    // Headers: Block Names
                    var sortedKeys = remainingBlockCounts.Keys.OrderBy(k => k).ToList();
                    sw.WriteLine(string.Join(",", sortedKeys));
                    
                    // Data: Counts
                    var counts = sortedKeys.Select(k => remainingBlockCounts[k].ToString()).ToList();
                    sw.WriteLine(string.Join(",", counts));
                }

                sw.WriteLine("------------------------------------------");
            }

            Debug.Log($"<color=green><b>Test results appended successfully to:</b></color> {path}");
        }
        catch (IOException e)
        {
            // Specifically handle cases where the file is locked by another process (like Excel)
            Debug.LogError($"<color=red><b>Failed to write CSV:</b></color> The file might be open in Excel. Close it and try again.\nDetails: {e.Message}");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"<color=red><b>An unexpected error occurred:</b></color> {e.Message}");
        }
    }

    private IEnumerator AutoPlayRoutine()
    {
        while (currentRun < targetRuns && isTesting)
        {
            if (BlockSpawner_2D.Instance == null || GridManager_2D.Instance == null)
            {
                yield return new WaitForSeconds(0.5f);
                continue;
            }

            var spawnedBlocks = BlockSpawner_2D.Instance.GetSpawnedBlocks();
            if (BlockSpawner_2D.Instance.IsProcessingPlacement)
            {
                yield return null;
                continue;
            }
            if (spawnedBlocks == null || spawnedBlocks.Count == 0)
            {
                yield return new WaitForSeconds(0.5f);
                continue;
            }

            GameObject selectedBlockGO = null;
            MoveSelection bestSelection = new MoveSelection { isValid = false, score = float.MinValue };

            foreach (var blockGO in spawnedBlocks)
            {
                if (blockGO == null || !blockGO.activeInHierarchy) continue;
                
                Block_2D block = blockGO.GetComponent<Block_2D>();
                var move = EvaluateBestMove(block);

                if (move.isValid && move.score > bestSelection.score)
                {
                    bestSelection = move;
                    selectedBlockGO = blockGO;
                }
            }

            if (bestSelection.isValid && selectedBlockGO != null)
            {
                Block_2D blockScript = selectedBlockGO.GetComponent<Block_2D>();
                BlockSpawner_2D.Instance.BlockPlaced(selectedBlockGO, bestSelection.pos, blockScript.GetShape(), blockScript.blockColor);
                Destroy(selectedBlockGO);
                yield return new WaitForSeconds(moveDelay);
            }
            else
            {
                OnGameOver();
                if (currentRun < targetRuns && isTesting)
                {
                    yield return new WaitForSeconds(1.0f);
                    RestartGame();
                    yield return new WaitForSeconds(1.5f);
                }
            }
            yield return null;
        }
        
        if (currentRun >= targetRuns)
        {
            ExportToCSV();
            Debug.Log("<color=cyan><b>Target Runs completed! Auto-exported results to CSV.</b></color>");
        }

        isTesting = false;
        testCoroutine = null;
        if (AdManager.Instance != null) AdManager.Instance.EnableAds = adsBeforeTest;
        Debug.Log("Auto Test Finished.");
    }

    private struct MoveSelection
    {
        public bool isValid;
        public Vector2Int pos;
        public float score;
    }

    private MoveSelection EvaluateBestMove(Block_2D block)
    {
        List<MoveSelection> options = new List<MoveSelection>();
        var shape = block.GetShape();

        for (int r = 0; r < 9; r++)
        {
            for (int c = 0; c < 9; c++)
            {
                Vector2Int pos = new Vector2Int(c, r);
                if (GridManager_2D.Instance.IsValidPlacement(pos, shape))
                {
                    float score = CalculateHeuristicScore(pos, shape);
                    options.Add(new MoveSelection { isValid = true, pos = pos, score = score });
                }
            }
        }

        if (options.Count == 0) return new MoveSelection { isValid = false };

        float maxScore = options.Max(o => o.score);
        var bestOptions = options.Where(o => Mathf.Approximately(o.score, maxScore)).ToList();
        return bestOptions[Random.Range(0, bestOptions.Count)];
    }

    private float CalculateHeuristicScore(Vector2Int pos, List<Vector2Int> shape)
    {
        float score = 0;
        int currentCombo = GameManager_2D.Instance != null ? GameManager_2D.Instance.combo : 0;

        // 1. Clears (High Priority)
        int clearCells = GridManager_2D.Instance.GetPotentialClearedCells(pos, shape).Count;
        score += clearCells * 200f;

        // 1.1 Combo Weight
        if (clearCells > 0)
        {
            // Bonus for maintaining or starting a combo
            // The higher the current combo, the more we want to keep it going
            score += (currentCombo + 1) * comboWeight;
        }
        else if (currentCombo > 0)
        {
            // Penalty for losing the current combo
            score -= currentCombo * comboWeight * 0.5f;
        }

        // 2. Edge/Corner Bonus (Keep center open)
        float distFromCenter = Vector2.Distance(new Vector2(pos.x, pos.y), new Vector2(4, 4));
        score += distFromCenter * 20f;

        // 3. Simple Neighbor Heuristic (Count adjacent cells already occupied)
        // We look for existing neighbors around the landing spots
        foreach (var offset in shape)
        {
            int r = pos.y - offset.y;
            int c = pos.x + offset.x;
            if (r == 0 || r == 8 || c == 0 || c == 8) score += 10f; // Edge bonus per cell
        }
        
        return score;
    }

    private void OnGameOver()
    {
        if (GameManager_2D.Instance != null)
        {
            int finalScore = GameManager_2D.Instance.GetScore();
            lastScore = finalScore;
            totalScoreSum += finalScore;
            currentRun++;
            averageScore = (float)totalScoreSum / currentRun;

            // Track remaining blocks
            if (BlockSpawner_2D.Instance != null)
            {
                var remaining = BlockSpawner_2D.Instance.GetSpawnedBlocks();
                foreach (var blockGO in remaining)
                {
                    if (blockGO != null)
                    {
                        Block_2D block = blockGO.GetComponent<Block_2D>();
                        if (block != null && block.BlockData != null)
                        {
                            string blockName = block.BlockData.name;
                            if (remainingBlockCounts.ContainsKey(blockName))
                            {
                                remainingBlockCounts[blockName]++;
                            }
                            else
                            {
                                remainingBlockCounts[blockName] = 1;
                            }
                        }
                    }
                }
            }

            Debug.Log($"Run {currentRun} Finished. Score: {finalScore} | Avg: {averageScore:F1}");
        }
    }

    private void RestartGame()
    {
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }
}

#if UNITY_EDITOR
[UnityEditor.CustomEditor(typeof(BlockdokuAutoTester))]
public class BlockdokuAutoTesterEditor : UnityEditor.Editor
{
    public override void OnInspectorGUI()
    {
        base.OnInspectorGUI();

        BlockdokuAutoTester tester = (BlockdokuAutoTester)target;

        GUILayout.Space(15);
        GUILayout.Label("Simulation Controls", UnityEditor.EditorStyles.boldLabel);
        
        GUI.backgroundColor = tester.isTesting ? Color.red : Color.green;
        string startBtnLabel = tester.isTesting ? "Testing in Progress..." : "Start Auto Test";
        
        if (GUILayout.Button(startBtnLabel, GUILayout.Height(40)))
        {
            if (!tester.isTesting) tester.StartTest();
            else tester.StopTest();
        }

        GUI.backgroundColor = Color.white;
        GUILayout.Space(10);

        if (GUILayout.Button("Export Results to CSV (Excel)", GUILayout.Height(30)))
        {
            tester.ExportToCSV();
        }

        if (tester.isTesting)
        {
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
            UnityEditor.SceneView.RepaintAll();
        }
    }
}
#endif

#if UNITY_EDITOR || DEVELOPMENT_BUILD
// Session-only mode. A cold launch always starts with the player's files.
// Resume explicitly reopens the separate QA save after process termination.
[DisallowMultipleComponent]
public sealed class BlockdokuQA : MonoBehaviour
{
    public static bool Active { get; private set; }
    static string scenario;
    static string measurement;
    static int rankBest;
    GameObject ranks;
    InputField baseline;
    Text rankInfo;
    GameManager_2D game;
    GameObject menu;
    GameObject shield;
    Text launchLabel;
    Text status;
    RectTransform safe;
    bool measuring;
    bool switching;
    readonly Color navy = new Color32(20, 43, 72, 255);
    readonly Color blue = new Color32(39, 91, 151, 255);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void ResetSession()
    {
        Active = false;
        scenario = measurement = null;
        rankBest = 1000;
    }

    public static void LogBoard(string action, Board data)
    {
        var line = new StringBuilder("[BDQA] ").Append(DateTime.UtcNow.ToString("O")).Append(' ').Append(action)
            .Append(" score=").Append(data.score).Append(" combo=").Append(data.combo).Append(" board=");
        foreach (bool cell in data.cellOccupiedStates) line.Append(cell ? '1' : '0');
        line.Append(" hand(slot:index:rotation)=");
        if (data.blocks?.blocks != null)
            foreach (var item in data.blocks.blocks)
                if (item != null) line.Append($" {item.spawnIndex}:{item.blockArrayIndex}:{item.rotationStep}");
        Debug.Log(line.ToString());
    }

    public static Board BuildBoard(string id, BlockSpawner_2D spawner)
    {
        var board = new Board { blocks = new BlockSpawner_2D.BlockSaveDatas_2D { blocks = new List<Piece>() } };
        for (int i = 0; i < 81; i++) board.cellColors.Add((Color)new Color32(64, 160, 235, 255));
        void Add(string name, int rotation = 0)
        {
            int index = spawner.AllPossibleBlocks.FindIndex(b => b.name == name);
            if (index < 0) throw new InvalidOperationException("Missing Blockdoku asset: " + name);
            board.blocks.blocks.Add(new Piece { blockArrayIndex = index, spawnIndex = board.blocks.blocks.Count,
                rotationStep = rotation, blockColor = Color.yellow });
        }

        switch (id)
        {
            case "FC06":
            case "FC07":
            case "SV02":
                for (int c = 0; c < 8; c++)
                {
                    board.cellOccupiedStates[c] = true;
                    if (id == "FC06") board.cellOccupiedStates[36 + c] = true;
                }
                if (id == "FC06") board.cellOccupiedStates[45] = true;
                Add("Dot");
                break;
            case "GO01":
            case "GO02":
            case "GO03":
            case "RK01":
            case "RK02":
                for (int r = 0; r < 9; r += 2)
                    for (int c = 0; c < 9; c += 2) board.cellOccupiedStates[r * 9 + c] = true;
                Add("O");
                if (id == "GO02" || id == "GO03") Add("Dot");
                if (id == "RK01") board.score = rankBest + 1;
                if (id == "RK02") board.score = rankBest - 1;
                if (id == "GO03") board.score = SaveManager.LoadData<PersonalData>("personal.json").bestScore + 10;
                break;
            case "IN02":
                Add("I5"); Add("I5", 1); Add("I5");
                break;
            case "SV03":
                Add("Dot"); Add("O"); Add("I5", 1);
                break;
            case "SY01":
                board.cellOccupiedStates[10] = true;
                Add("Dot");
                break;
            default: throw new ArgumentException(id);
        }
        return board;
    }

    bool Busy()
    {
        if (switching || GameNavigation.IsTransitioning || RankingOverlay.IsOpen || game.blockSpawner.IsProcessingPlacement ||
            (AdManager.Instance != null && AdManager.Instance.IsShowingAd) ||
            (BlockdokuAutoTester.Instance != null && BlockdokuAutoTester.Instance.isTesting)) return true;
        foreach (var go in game.blockSpawner.GetSpawnedBlocks())
            if (go && go.GetComponent<Block_2D>().IsDragging) return true;
        return false;
    }

    public bool RunRanking(string id, string input)
    {
        if (Busy() || measuring || (id != "RK01" && id != "RK02")) return false;
        if (!int.TryParse(input, out var value) || value < 1 || value > 999999999 ||
            (id == "RK02" && value < 2))
        {
            rankInfo.text = "Best: 1 - 999999999 (RK02: minimum 2)";
            return false;
        }
        rankBest = value;
        OpenScenario(id);
        return switching;
    }

    public void OpenScenario(string id)
    {
        if (Busy() || measuring) return;
        bool previous = Active;
        Active = id != "LIVE";
        try
        {
            if (id == "RESUME")
            {
                if (!SaveManager.Exists("save.json"))
                {
                    Active = previous;
                    status.text = "No QA save found";
                    return;
                }
            }
            else if (Active)
            {
                var board = BuildBoard(id, game.blockSpawner);
                if (id == "RK01" || id == "RK02")
                {
                    SaveManager.SaveData("personal.json", new PersonalData { bestScore = rankBest });
                    if (!SaveManager.TryLoadData<PersonalData>("personal.json", out var seeded) ||
                        seeded.bestScore != rankBest)
                    {
                        Active = previous;
                        rankInfo.text = "QA best save failed";
                        return;
                    }
                }
                SaveManager.SaveData("save.json", board);
                if (!SaveManager.TryLoadData<Board>("save.json", out var saved) ||
                    JsonUtility.ToJson(saved) != JsonUtility.ToJson(board))
                {
                    Active = previous;
                    status.text = "QA save failed";
                    return;
                }
            }
        }
        catch
        {
            Active = previous;
            throw;
        }
        scenario = id;
        switching = true;
        game.PrepareQaReload();
        menu.SetActive(false);
        SceneManager.LoadScene(game.gameObject.scene.name);
    }

    void Start()
    {
        game = GetComponent<GameManager_2D>();
        var canvas = new GameObject("Blockdoku QA", typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;
        safe = Rect(canvas.transform, "Safe area", 0, 0, 1, 1);
        UpdateBounds();
        shield = Rect(canvas.transform, "Measurement input shield", 0, 0, 1, 1).gameObject;
        shield.transform.SetAsFirstSibling();
        shield.AddComponent<Image>().color = Color.clear;
        shield.SetActive(false);
        launchLabel = ButtonAt(safe, Active ? "QA *" : "QA", .01f, .096f, .135f, .14f, Toggle);
        if (Active)
        {
            var hint = scenario switch
            {
                "FC06" or "FC07" or "SV02" => "Dot > (0,8)",
                "GO02" or "GO03" => "Dot > (1,1)",
                "SY01" => "Dot > (1,7)",
                _ => "Local only"
            };
            Label(safe, scenario + "  " + hint, .15f, .096f, .59f, .14f).color = navy;
        }
        menu = Rect(safe, "QA controls", 0, 0, 1, 1).gameObject;
        menu.AddComponent<Image>().color = new Color(0.025f, .065f, .14f, .97f);
        Label(menu.transform, "BLOCKDOKU   /   QA", .06f, .03f, .94f, .09f);
        status = Label(menu.transform, "", .03f, .095f, .97f, .175f);
        string[] ids = { "FC06", "FC07", "SV02", "SV03", "GO01", "GO02", "GO03", "IN02", "SY01", "RESUME" };
        string[] labels = { "FC06   9 left", "FC07   Full clear", "SV02   Last piece", "SV03   Save hand",
            "GO01   No moves", "GO02   One move", "GO03   New best", "IN02   Long pieces", "SY01   Mirror", "Resume QA save" };
        for (int i = 0; i < ids.Length; i++)
        {
            string id = ids[i];
            float x = .04f + (i % 2) * .47f, y = .19f + (i / 2) * .082f;
            ButtonAt(menu.transform, labels[i], x, y, x + .45f, y + .073f, () => OpenScenario(id));
        }
        ButtonAt(menu.transform, "Idle 30s", .04f, .6f, .49f, .67f, () => Measure(false));
        ButtonAt(menu.transform, "FX02   FX x30", .51f, .6f, .96f, .67f, () => Measure(true));
        ButtonAt(menu.transform, "Normal game", .04f, .69f, .49f, .76f, () => OpenScenario("LIVE"));
        ButtonAt(menu.transform, "Close", .51f, .69f, .96f, .76f, Toggle);
        ButtonAt(menu.transform, "RK01 / RK02   Ranking test", .04f, .77f, .96f, .835f, ShowRanks);
        BuildRanks();
        menu.SetActive(false);
    }

    bool RankResult => Active && (scenario == "RK01" || scenario == "RK02") && game.IsGameOver();

    void BuildRanks()
    {
        ranks = Rect(safe, "QA Ranking", 0, 0, 1, 1).gameObject;
        ranks.AddComponent<Image>().color = navy;
        var root = ranks.transform;
        Label(root, "RANKING   /   QA ONLY", .05f, .04f, .95f, .1f);
        rankInfo = Label(root, "", .04f, .12f, .96f, .215f);
        Label(root, "Starting best", .05f, .24f, .46f, .32f);
        var input = Rect(root, "Best score", .48f, .24f, .95f, .32f);
        input.gameObject.AddComponent<Image>().color = blue;
        var number = Label(input, "", .04f, .1f, .96f, .9f);
        number.resizeTextForBestFit = false;
        number.fontSize = Mathf.Clamp(Mathf.RoundToInt(Screen.width * .05f), 16, 60);
        baseline = input.gameObject.AddComponent<InputField>();
        baseline.textComponent = number;
        baseline.contentType = InputField.ContentType.IntegerNumber;
        baseline.characterLimit = 9;
        ButtonAt(root, "RK01   Best + 1", .04f, .35f, .49f, .43f, () => RunRanking("RK01", baseline.text));
        ButtonAt(root, "RK02   Best - 1", .51f, .35f, .96f, .43f, () => RunRanking("RK02", baseline.text));
        Label(root, "Replaces QA save and QA best. Ends the round.", .04f, .445f, .96f, .49f);
        ButtonAt(root, "Send result to QA board", .04f, .51f, .96f, .59f, () => ServerAction(true));
        ButtonAt(root, "Open QA board", .04f, .61f, .96f, .69f, () => ServerAction(false));
        ButtonAt(root, "Back", .04f, .73f, .96f, .805f, () => ranks.SetActive(false));
        ranks.SetActive(false);
    }

    void ShowRanks()
    {
        ranks.SetActive(true);
        baseline.text = (RankResult ? game.GetBestScore() : rankBest).ToString();
        var service = PlayGamesService.Instance;
        string result = RankResult ? $"{scenario}   Start {rankBest}   Final {game.GetScore()}   Best {game.GetBestScore()}" : "Enter a test best score";
        rankInfo.text = result + "\n" + (!service || !service.HasQaBoard ? "Local only - QA board not configured" :
            !service.IsAuthenticated ? "Sign in for QA uploads" : "Dedicated QA board available");
    }

    void ServerAction(bool send)
    {
        var service = PlayGamesService.Instance;
        if (!service || !service.HasQaBoard) { rankInfo.text = "Set a separate Blockdoku QA board ID"; return; }
        if (!service.IsAuthenticated) { rankInfo.text = "Sign in first"; return; }
        if (service.QaSending || service.IsLeaderboardBusy) return;
        if (!send) { service.ShowQaBoard(); return; }
        if (!RankResult) { rankInfo.text = "Run RK01 or RK02 first"; return; }
        service.UploadQaScore(game.GetScore());
        StartCoroutine(WatchUpload(service));
    }

    IEnumerator WatchUpload(PlayGamesService service)
    {
        rankInfo.text = service.QaRankStatus;
        while (service && service.QaSending) yield return null;
        if (service) rankInfo.text = service.QaRankStatus + "\nOpen QA board to verify the best";
    }

    void Toggle()
    {
        if (measuring)
        {
            StopAllCoroutines();
            FinishSample("Cancelled");
            return;
        }
        if (menu.activeSelf) { menu.SetActive(false); return; }
        if (Busy()) return;
        status.text = $"{(Active ? "QA" : "Normal")}   Score {game.GetScore()}   Combo {game.combo}   Best {game.GetBestScore()}\n" +
            (measurement ?? "Board coordinates start at (0,0)");
        menu.SetActive(true);
    }

    void Measure(bool fx)
    {
        if (!Active || game.IsGameOver() || Busy())
        {
            status.text = "Load a playable QA preset first";
            return;
        }
        menu.SetActive(false);
        measuring = true;
        shield.SetActive(true);
        launchLabel.text = "Stop";
        StartCoroutine(Sample(fx));
    }

    void FinishSample(string result)
    {
        measuring = false;
        measurement = result;
        shield.SetActive(false);
        launchLabel.text = "QA *";
        Toggle();
    }

    IEnumerator Sample(bool fx)
    {
        var values = new List<float>(10000);
        var grid = game.gridManager;
        yield return new WaitForSecondsRealtime(1);
        if (fx)
        {
            for (int i = 0; i < 30; i++)
            {
                grid.PlayFullClearAnimation();
                if (!grid.BorderEffect || !grid.BorderEffect.IsPlaying)
                {
                    FinishSample("Effect unavailable");
                    yield break;
                }
                do { yield return null; values.Add(Time.unscaledDeltaTime * 1000); }
                while (grid.BorderEffect.IsPlaying);
            }
        }
        else
        {
            float end = Time.realtimeSinceStartup + 30;
            do { yield return null; values.Add(Time.unscaledDeltaTime * 1000); } while (Time.realtimeSinceStartup < end);
        }
        var name = (fx ? "FX30" : "Idle30") + "-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + ".csv";
        var csv = new StringBuilder("frame_ms\n");
        foreach (var ms in values) csv.AppendLine(ms.ToString("F4", System.Globalization.CultureInfo.InvariantCulture));
        values.Sort();
        float p95 = values[Mathf.CeilToInt(values.Count * .95f) - 1];
        float slow = 100f * values.FindAll(v => v > 33.3f).Count / values.Count;
        measurement = $"{(fx ? "FX30" : "Idle30")}   p95 {p95:F2}ms   >33.3ms {slow:F1}%";
        string file = Path.Combine(SaveManager.DataDirectory, name);
        try { File.WriteAllText(file, csv.ToString()); Debug.Log("[BDQA] " + measurement + " " + file); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        { Debug.LogWarning(e.Message); measurement += " / CSV failed"; }
        FinishSample(measurement);
    }

    void OnApplicationPause(bool paused)
    {
        if (paused && measuring) Toggle();
    }

    void UpdateBounds()
    {
        var area = Screen.safeArea;
        if (area.width <= 0 || area.height <= 0) return;
        var screen = new Vector2(Screen.width, Screen.height);
        safe.anchorMin = area.min / screen;
        safe.anchorMax = area.max / screen;
    }

    static RectTransform Rect(Transform root, string name, float l, float t, float r, float b)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(root, false);
        rect.anchorMin = new Vector2(l, 1 - b);
        rect.anchorMax = new Vector2(r, 1 - t);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    static Text Label(Transform parent, string value, float l, float t, float r, float b)
    {
        var text = Rect(parent, value, l, t, r, b).gameObject.AddComponent<Text>();
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 8;
        text.resizeTextMaxSize = 64;
        text.alignment = TextAnchor.MiddleCenter;
        text.raycastTarget = false;
        text.text = value;
        return text;
    }

    Text ButtonAt(Transform parent, string title, float l, float t, float r, float b, UnityEngine.Events.UnityAction click)
    {
        var go = Rect(parent, title, l, t, r, b).gameObject;
        var image = go.AddComponent<Image>();
        image.color = blue;
        go.AddComponent<Button>().onClick.AddListener(click);
        return Label(go.transform, title, .04f, .15f, .96f, .85f);
    }
}
#endif
