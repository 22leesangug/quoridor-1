using System.Collections.Generic;
using UnityEngine;
using QuoridorAI;

// Presentation only: all destinations come from the game's existing legal-move rules.
public class QuoridorMoveHints : MonoBehaviour
{
    readonly List<GameObject> markers = new List<GameObject>();
    Mesh arrow;
    Material material;
    public int VisibleCount { get; private set; }

    void Awake()
    {
        material = new Material(Shader.Find("Sprites/Default"));
        material.color = new Color(.12f, 1f, .35f, .95f);
        arrow = new Mesh { name = "Legal move arrow" };
        // A filled shaft and triangular head, pointing along local +Z.
        arrow.vertices = new[] {
            new Vector3(-1.2f,0,-4), new Vector3(-1.2f,0,0), new Vector3(1.2f,0,0), new Vector3(1.2f,0,-4),
            new Vector3(-3.5f,0,0), new Vector3(0,0,4), new Vector3(3.5f,0,0)
        };
        arrow.triangles = new[] { 0,1,2,0,2,3,4,5,6 };
        arrow.RecalculateNormals();
        // Cancel the manager's non-uniform scale before rotating individual arrows.
        var root = new GameObject("Move arrows").transform;
        root.SetParent(transform, true);
        for (int i = 0; i < 8; i++)
        {
            var marker = new GameObject("Legal move " + i, typeof(MeshFilter), typeof(MeshRenderer));
            marker.transform.SetParent(root, false);
            marker.GetComponent<MeshFilter>().sharedMesh = arrow;
            var renderer = marker.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            marker.SetActive(false);
            markers.Add(marker);
        }
    }

    void LateUpdate()
    {
        VisibleCount = 0;
        var gm = GameManager.Instance;
        if (gm != null)
        {
            Transform pawn = gm.currentTurn == GameManager.TurnState.Player1 ? gm.player1 : gm.player2;
            var player = pawn != null ? pawn.GetComponent<PlayerMovement>() : null;
            if (player != null && player.CanShowMoveHints)
            {
                foreach (var move in player.GetLegalMoves())
                {
                    var marker = markers[VisibleCount++];
                    marker.transform.position = new Vector3(QuoridorBoard.CellToWorld(move.x), 1.08f, QuoridorBoard.CellToWorld(move.y));
                    Vector3 direction = marker.transform.position - pawn.position;
                    direction.y = 0;
                    marker.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
                    marker.SetActive(true);
                }
            }
        }
        for (int i = VisibleCount; i < markers.Count; i++) markers[i].SetActive(false);
    }

    void OnDestroy()
    {
        if (arrow != null) Destroy(arrow);
        if (material != null) Destroy(material);
    }
}
