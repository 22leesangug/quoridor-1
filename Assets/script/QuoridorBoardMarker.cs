using QuoridorAI;
using UnityEngine;

// 보드 위에 "이 수" 를 표시만 하는 마커 (칸 위의 원판 또는 반투명 벽). 보드 상태는 바꾸지 않는다.
// AI 코치가 복기 화면에서 코치의 최선 수를 보여 줄 때 쓴다.
public class QuoridorBoardMarker
{
    private const float CellY = 1.06f; // 초록 이동 화살표(1.08) 바로 아래
    private const float WallY = 0.5f;  // 실제 벽과 같은 높이

    private readonly string name;
    private readonly Color color;

    private GameObject cell;
    private GameObject wall;
    private Mesh disc;
    private Material cellMaterial;
    private Material wallMaterial;

    public bool Visible { get; private set; }

    public QuoridorBoardMarker(string name, Color color)
    {
        this.name = name;
        this.color = color;
    }

    // board 에서 player(0/1)가 action 을 둔다면 놓일 자리를 표시한다. 표시할 수 없으면 false
    public bool Show(QuoridorBoard board, int player, int action)
    {
        Hide();
        if (board == null || action < 0) return false;

        if (QuoridorBoard.IsPawnAction(action))
        {
            int tx, ty;
            if (!board.TryGetPawnTarget(player, action, out tx, out ty)) return false;
            EnsureCell();
            cell.transform.position = new Vector3(QuoridorBoard.CellToWorld(tx), CellY, QuoridorBoard.CellToWorld(ty));
            cell.SetActive(true);
        }
        else
        {
            if (!EnsureWall()) return false;
            bool horizontal;
            int wx, wy;
            QuoridorBoard.DecodeWall(action, out horizontal, out wx, out wy);
            // 위치와 회전은 실제로 벽을 둘 때(PlayerMovement.ExecuteBoardAction)와 같은 기준
            wall.transform.position = new Vector3(QuoridorBoard.WallIndexToWorld(wx), WallY, QuoridorBoard.WallIndexToWorld(wy));
            wall.transform.rotation = horizontal ? Quaternion.Euler(90, 90, 0) : Quaternion.Euler(90, 0, 0);
            wall.SetActive(true);
            PlayerMovement.GroundWall(wall.transform); // 놓인 벽과 같은 높이·바닥으로 맞춘다
        }

        Visible = true;
        return true;
    }

    public void Hide()
    {
        Visible = false;
        if (cell != null) cell.SetActive(false);
        if (wall != null) wall.SetActive(false);
    }

    // 눈에 띄도록 천천히 깜빡인다 (배속·일시정지와 무관하게 실제 시간 기준)
    public void Pulse()
    {
        if (!Visible) return;
        Color c = color;
        c.a = Mathf.Lerp(0.4f, 0.95f, (Mathf.Sin(Time.unscaledTime * 5f) + 1f) * 0.5f);
        if (cellMaterial != null) cellMaterial.color = c;
        if (wallMaterial != null) wallMaterial.color = c;
    }

    public void Destroy()
    {
        if (cell != null) Object.Destroy(cell);
        if (wall != null) Object.Destroy(wall);
        if (disc != null) Object.Destroy(disc);
        if (cellMaterial != null) Object.Destroy(cellMaterial);
        if (wallMaterial != null) Object.Destroy(wallMaterial);
    }

    void EnsureCell()
    {
        if (cell != null) return;

        const int segments = 32;
        const float radius = 4.6f;
        Vector3[] vertices = new Vector3[segments + 1];
        int[] triangles = new int[segments * 3];
        vertices[0] = Vector3.zero;
        for (int i = 0; i < segments; i++)
        {
            float angle = Mathf.PI * 2f * i / segments;
            vertices[i + 1] = new Vector3(Mathf.Sin(angle) * radius, 0f, Mathf.Cos(angle) * radius);
            triangles[i * 3] = 0;
            triangles[i * 3 + 1] = i + 1;
            triangles[i * 3 + 2] = (i + 1) % segments + 1;
        }
        disc = new Mesh { name = name + " disc" };
        disc.vertices = vertices;
        disc.triangles = triangles;
        disc.RecalculateNormals();

        cellMaterial = new Material(Shader.Find("Sprites/Default"));
        cellMaterial.color = color;

        cell = new GameObject(name + " cell", typeof(MeshFilter), typeof(MeshRenderer));
        cell.GetComponent<MeshFilter>().sharedMesh = disc;
        MeshRenderer renderer = cell.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = cellMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        cell.SetActive(false);
    }

    // 플레이어의 유령 벽을 복제해 색만 바꾼다 (모양과 크기가 실제 벽과 같다)
    bool EnsureWall()
    {
        if (wall != null) return true;

        PlayerMovement source = null;
        foreach (PlayerMovement p in Object.FindObjectsOfType<PlayerMovement>())
            if (p.ghostWall != null) { source = p; break; }
        if (source == null) return false;

        wall = Object.Instantiate(source.ghostWall);
        wall.name = name + " wall";
        foreach (Collider col in wall.GetComponentsInChildren<Collider>(true)) Object.Destroy(col);

        wallMaterial = (source.blueTransparent != null)
            ? new Material(source.blueTransparent)
            : new Material(Shader.Find("Sprites/Default"));
        wallMaterial.color = color;

        foreach (Renderer r in wall.GetComponentsInChildren<Renderer>(true))
        {
            r.enabled = true;
            r.sharedMaterial = wallMaterial;
        }
        wall.SetActive(false);
        return true;
    }
}
