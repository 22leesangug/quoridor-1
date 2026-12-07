using System.Collections.Generic;
using UnityEngine;
using QuoridorAI;

// Presentation only: all destinations come from the game's existing legal-move rules.
public class QuoridorMoveHints : MonoBehaviour
{
    readonly List<GameObject> markers = new List<GameObject>();
    readonly List<GameObject> shadows = new List<GameObject>();
    Mesh shadowMesh;
    Material shadowMaterial;
    Mesh arrow;
    Material material;
    public int VisibleCount { get; private set; }

    void Awake()
    {
        material = new Material(Shader.Find("Sprites/Default"));
        material.color = new Color(1f, 1f, 1f, .30f);
        arrow = CreateRoundedArrow();
        shadowMaterial = new Material(Shader.Find("Sprites/Default"));
        shadowMaterial.color = new Color(0,0,0,.16f);
        shadowMesh = CreateShadow();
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
            var shadow = new GameObject("Move arrow shadow " + i, typeof(MeshFilter), typeof(MeshRenderer));
            shadow.transform.SetParent(root,false);
            shadow.GetComponent<MeshFilter>().sharedMesh=shadowMesh;
            var shadowRenderer=shadow.GetComponent<MeshRenderer>();
            shadowRenderer.sharedMaterial=shadowMaterial;
            shadowRenderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            shadowRenderer.receiveShadows=false;
            shadow.SetActive(false);shadows.Add(shadow);
        }
    }

    static Mesh CreateShadow()
    {
        var mesh=new Mesh{name="Soft hover shadow"};
        var v=new Vector3[25];var c=new Color[25];var t=new int[72];
        c[0]=Color.white;
        for(int i=0;i<24;i++)
        {
            float angle=i*Mathf.PI*2/24;
            v[i+1]=new Vector3(Mathf.Cos(angle)*2.8f,0,Mathf.Sin(angle)*3.2f);
            c[i+1]=new Color(1,1,1,0);
            t[i*3]=0;t[i*3+1]=(i+1)%24+1;t[i*3+2]=i+1;
        }
        mesh.vertices=v;mesh.colors=c;mesh.triangles=t;mesh.RecalculateBounds();return mesh;
    }

    static Mesh CreateRoundedArrow()
    {
        // A rounded silhouette, with a shallow side and bevel, points along local +Z.
        Vector2[] corners = {
            new Vector2(-1.35f,-3.8f), new Vector2(1.35f,-3.8f),
            new Vector2(1.35f,-.3f), new Vector2(3.5f,-.3f),
            new Vector2(0,3.9f), new Vector2(-3.5f,-.3f), new Vector2(-1.35f,-.3f)
        };
        var outline = new List<Vector2>();
        for (int i=0;i<corners.Length;i++)
        {
            Vector2 c=corners[i];
            Vector2 before=c+(corners[(i+corners.Length-1)%corners.Length]-c).normalized*.48f;
            Vector2 after=c+(corners[(i+1)%corners.Length]-c).normalized*.48f;
            for(int step=0;step<=5;step++)
            {
                float t=step/5f;
                outline.Add((1-t)*(1-t)*before+2*(1-t)*t*c+t*t*after);
            }
        }
        int count=outline.Count;
        var vertices=new List<Vector3>();var colors=new List<Color>();var triangles=new List<int>();
        for(int ring=0;ring<3;ring++)
        {
            float y=ring==0?0: ring==1?.25f:.48f;
            float scale=ring==2?.87f:1f;
            foreach(Vector2 point in outline)
            {
                vertices.Add(new Vector3(point.x*scale,y,point.y*scale));
                colors.Add(ring==0?new Color(.43f,.46f,.49f):ring==1?new Color(.71f,.74f,.77f):new Color(.96f,.97f,.98f));
            }
        }
        for(int ring=0;ring<2;ring++) for(int i=0;i<count;i++)
        {
            int a=ring*count+i,b=ring*count+(i+1)%count,c=a+count,d=b+count;
            triangles.AddRange(new[]{a,c,b,b,c,d});
        }
        // Ear clipping keeps the two concave shoulder corners out of the top triangles.
        var remaining=new List<int>();for(int i=0;i<count;i++) remaining.Add(i);
        int guard=count*count;
        while(remaining.Count>2 && guard-->0)
        {
            bool clipped=false;
            for(int i=0;i<remaining.Count;i++)
            {
                int a=remaining[(i+remaining.Count-1)%remaining.Count],b=remaining[i],c=remaining[(i+1)%remaining.Count];
                if(Cross(outline[b]-outline[a],outline[c]-outline[b])<=.00001f) continue;
                bool contains=false;
                foreach(int j in remaining)
                {
                    if(j==a||j==b||j==c)continue;
                    Vector2 p=outline[j];
                    if(Cross(outline[b]-outline[a],p-outline[a])>=0 &&
                        Cross(outline[c]-outline[b],p-outline[b])>=0 &&
                        Cross(outline[a]-outline[c],p-outline[c])>=0){contains=true;break;}
                }
                if(contains)continue;
                triangles.AddRange(new[]{2*count+a,2*count+c,2*count+b});
                remaining.RemoveAt(i);clipped=true;break;
            }
            if(!clipped)break;
        }
        var mesh=new Mesh{name="Rounded beveled move arrow"};
        mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(triangles,0);
        mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }

    static float Cross(Vector2 a,Vector2 b) { return a.x*b.y-a.y*b.x; }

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
                    int ownerLayer=LayerMask.NameToLayer(player.playerNumber==1?"PreviewP1":"PreviewP2");
                    if(ownerLayer>=0) marker.layer=ownerLayer;
                    float hover = 2.8f + .85f * Mathf.Sin(Time.time * Mathf.PI * 1.2f);
                    marker.transform.position = new Vector3(QuoridorBoard.CellToWorld(move.x), hover, QuoridorBoard.CellToWorld(move.y));
                    Vector3 direction = marker.transform.position - pawn.position;
                    direction.y = 0;
                    marker.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
                    marker.SetActive(true);
                    var shadow=shadows[VisibleCount-1];
                    if(ownerLayer>=0) shadow.layer=ownerLayer;
                    shadow.transform.position=new Vector3(marker.transform.position.x,1.04f,marker.transform.position.z);
                    shadow.transform.rotation=marker.transform.rotation;
                    shadow.transform.localScale=Vector3.one*(1f+(hover-2f)*.07f);
                    shadow.SetActive(true);
                }
            }
        }
        for (int i = VisibleCount; i < markers.Count; i++) { markers[i].SetActive(false); shadows[i].SetActive(false); }
    }

    void OnDestroy()
    {
        if (shadowMesh != null) Destroy(shadowMesh);
        if (shadowMaterial != null) Destroy(shadowMaterial);
        if (arrow != null) Destroy(arrow);
        if (material != null) Destroy(material);
    }
}
