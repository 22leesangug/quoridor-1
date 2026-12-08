using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Opt-in Unity-rendered menu concepts. Normal game startup is unaffected.
public class MenuDesignGallery : MonoBehaviour
{
    class Theme
    {
        public string name, subtitle, tag, bg, panel, accent, tile, baseColor;
        public int layout;
        public Theme(string n, string s, string t, string b, string p, string a, string ti, string ba, int l)
        { name=n; subtitle=s; tag=t; bg=b; panel=p; accent=a; tile=ti; baseColor=ba; layout=l; }
    }
    static readonly Theme[] themes = {
        new Theme("01 · WALNUT CLUB", "월넛 클럽", "THE CLASSIC STRATEGY CLUB", "EADDD2", "FFF6EB", "E8B79C", "EAC5A7", "B48A73", 0),
        new Theme("02 · NEON CIRCUIT", "네온 서킷", "OUTTHINK. OUTPLAY.", "D5E4EC", "F2F9FF", "A7CCE5", "B9D7E6", "709DB8", 1),
        new Theme("03 · IVORY ATELIER", "아이보리 아틀리에", "A BEAUTIFUL GAME OF DISTANCE", "EAE3CE", "FFFCED", "E2C885", "EDDEB5", "AF9A67", 0),
        new Theme("04 · EMERALD VAULT", "에메랄드 볼트", "EVERY MOVE HAS WEIGHT", "D7E9DF", "F3FFF5", "A8D6BC", "BCD9C4", "7CA68C", 2),
        new Theme("05 · MIDNIGHT OBSERVATORY", "미드나이트 천문대", "FIND YOUR OWN ORBIT", "E2DDEC", "FAF5FF", "C5B0E4", "D2C3E6", "9680AF", 0),
        new Theme("06 · TERRACOTTA STUDIO", "테라코타 스튜디오", "SMALL BOARD. BIG IDEAS.", "EEDDD6", "FFF5EF", "EDB39F", "E5C1B3", "B28C7E", 1),
        new Theme("07 · GLACIER LAB", "글레이셔 랩", "CLARITY IS YOUR ADVANTAGE", "D9EBEB", "F4FFFF", "A7D7D7", "BEDFDD", "7BA9AA", 2),
        new Theme("08 · CRIMSON ARENA", "크림슨 아레나", "ONE BOARD. TWO RIVALS.", "EDDCE3", "FFF4F9", "E5AFCA", "E7C5D6", "B787A0", 3),
        new Theme("09 · ZEN GARDEN", "젠 가든", "PAUSE. PLAN. PROCEED.", "E1E7D7", "FAFFF1", "C1D59C", "CFDDBB", "95A57B", 0),
        new Theme("10 · COBALT GALLERY", "코발트 갤러리", "MAKE YOUR NEXT MOVE", "EAE8D5", "FFFFF1", "E7D78F", "E7E1B9", "ADA16C", 3)
    };
    Font menuFont, titleFont;
    int selected;
    string output;
    Camera cam;
    GameObject stage;
    readonly List<Material> materials = new List<Material>();
    Theme T { get { return themes[selected]; } }
    Color C(string hex) { Color c; ColorUtility.TryParseHtmlString("#"+hex, out c); return c; }
    bool LightTheme { get { return true; } }
    Color Ink { get { return C(LightTheme ? "282F32" : "F7F5EB"); } }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        string[] args = Environment.GetCommandLineArgs();
        int i=Array.IndexOf(args,"-menuGallery");
        if(i<0 || i+1>=args.Length) return;
        var go=new GameObject("Menu design gallery");
        var gallery=go.AddComponent<MenuDesignGallery>();
        gallery.output=args[i+1];
    }
    IEnumerator Start()
    {
        foreach(var root in SceneManager.GetActiveScene().GetRootGameObjects())
            if(root!=gameObject) root.SetActive(false);
        menuFont=Font.CreateDynamicFontFromOSFont("Hancom MalangMalang Bold",40);
        titleFont=Font.CreateDynamicFontFromOSFont("Hancom MalangMalang Bold",80);
        QualitySettings.antiAliasing=8;
        Screen.SetResolution(1920,1080,false);
        yield return new WaitForSecondsRealtime(.6f);
        Directory.CreateDirectory(output);
        for(selected=0; selected<themes.Length; selected++)
        {
            BuildStage();
            yield return new WaitForSecondsRealtime(.35f);
            yield return new WaitForEndOfFrame();
            var shot=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,(selected+1).ToString("00")+".png"),shot.EncodeToPNG());
            Destroy(shot);
            Debug.Log("MENU_GALLERY_CAPTURE: "+T.name);
        }
        selected=0;
        File.WriteAllText(Path.Combine(output,"완료.txt"),"Unity rendered 10 concepts at 1920 x 1080.");
        Application.Quit();
    }
    Material Mat(string color, float metallic=0, float smooth=.4f)
    {
        var m=new Material(Shader.Find("Standard")); m.color=C(color);
        m.SetFloat("_Metallic",metallic);m.SetFloat("_Glossiness",smooth);materials.Add(m);return m;
    }
    GameObject Shape(PrimitiveType type, Vector3 pos, Vector3 scale, Material mat, Transform parent=null)
    {
        var g=GameObject.CreatePrimitive(type);g.transform.SetParent(parent==null?stage.transform:parent,false);
        g.transform.localPosition=pos;g.transform.localScale=scale;g.GetComponent<Renderer>().sharedMaterial=mat;
        Destroy(g.GetComponent<Collider>());return g;
    }
    void BuildStage()
    {
        if(stage!=null) Destroy(stage);
        foreach(var m in materials) Destroy(m);materials.Clear();
        stage=new GameObject("Theme "+T.name);
        var cameraObject=new GameObject("Gallery camera");cameraObject.transform.SetParent(stage.transform);
        cam=cameraObject.AddComponent<Camera>();cam.clearFlags=CameraClearFlags.SolidColor;cam.backgroundColor=C(T.bg);
        cam.orthographic=true;cam.orthographicSize=T.layout==2?9.8f:8.1f;
        float cx=T.layout==1?-4.4f:T.layout==2?0:4.5f;
        cam.transform.position=new Vector3(0,17,-14);cam.transform.LookAt(Vector3.zero);
        cam.transform.position-=cam.transform.right*cx;
        cam.farClipPlane=150;
        RenderSettings.ambientLight=C(T.bg)*.2f+Color.white*.18f;
        RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;
        var sunObject=new GameObject("Soft key light");sunObject.transform.SetParent(stage.transform);
        var sun=sunObject.AddComponent<Light>();sun.type=LightType.Directional;sun.intensity=.9f;
        sun.shadows=LightShadows.Soft;sun.shadowStrength=.65f;sunObject.transform.rotation=Quaternion.Euler(48,-35,0);
        var fillObject=new GameObject("Accent fill");fillObject.transform.SetParent(stage.transform);
        var fill=fillObject.AddComponent<Light>();fill.type=LightType.Point;fill.color=C(T.accent);fill.intensity=.65f;fill.range=30;
        fillObject.transform.position=new Vector3(2,5,1);
        var ground=Mat(T.bg,0,.15f);var frame=Mat(T.baseColor,.25f,.5f);var tile=Mat(T.tile,.12f,.45f);
        var accent=Mat(T.accent,.45f,.65f);var ivory=Mat("F1E9D4",.15f,.5f);
        Shape(PrimitiveType.Cube,new Vector3(0,-1.1f,0),new Vector3(100,.4f,100),ground);
        var board=new GameObject("Sculpted board");board.transform.SetParent(stage.transform);
        board.transform.rotation=Quaternion.identity;
        if(T.layout==2) board.transform.position=new Vector3(0,0,0);
        Shape(PrimitiveType.Cube,new Vector3(0,-.48f,0),new Vector3(10.6f,.6f,10.6f),frame,board.transform);
        Shape(PrimitiveType.Cube,new Vector3(0,-.12f,0),new Vector3(10.2f,.15f,10.2f),accent,board.transform);
        Shape(PrimitiveType.Cube,Vector3.zero,new Vector3(10,.12f,10),frame,board.transform);
        for(int x=0;x<9;x++) for(int z=0;z<9;z++)
            Shape(PrimitiveType.Cube,new Vector3(x-4,.13f,z-4),new Vector3(.87f,.2f,.87f),tile,board.transform);
        Pawn(new Vector3(-1,.3f,-3),accent,board.transform);
        Pawn(new Vector3(1,.3f,2),ivory,board.transform);
        foreach(var p in new[]{new Vector3(-1.5f,.65f,-.5f),new Vector3(2.5f,.65f,1.5f),new Vector3(-2.5f,.65f,2.5f)})
            Shape(PrimitiveType.Cube,p,new Vector3(1.9f,.95f,.14f),accent,board.transform);
        // A quiet studio floor and soft shadows keep attention on the board and menu.
    }
    void Pawn(Vector3 p,Material mat,Transform parent)
    {
        Shape(PrimitiveType.Cylinder,p,new Vector3(.7f,.12f,.7f),mat,parent);
        Shape(PrimitiveType.Cylinder,p+Vector3.up*.32f,new Vector3(.4f,.3f,.4f),mat,parent);
        Shape(PrimitiveType.Sphere,p+Vector3.up*.73f,Vector3.one*.55f,mat,parent);
    }
    void Box(Rect r,Color c) { GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=Color.white; }
    void Text(string value,Rect r,int size,Color color,bool bold=false,TextAnchor align=TextAnchor.UpperLeft)
    {
        var style=new GUIStyle(GUI.skin.label){font=value=="QUORIDOR"?titleFont:menuFont,fontSize=size,fontStyle=bold?FontStyle.Bold:FontStyle.Normal,alignment=align};
        style.normal.textColor=color;GUI.Label(r,value,style);
    }
    readonly Dictionary<string,Texture2D> softTextures = new Dictionary<string,Texture2D>();
    void SoftRect(Rect r, Color face, float radius, bool raised=true)
    {
        string key=selected+":"+r.width+":"+r.height+":"+face+":"+radius+":"+raised;
        Texture2D texture;
        const int pad=18;
        if(!softTextures.TryGetValue(key,out texture))
        {
            int w=Mathf.RoundToInt(r.width), h=Mathf.RoundToInt(r.height);
            texture=new Texture2D(w+pad*2,h+pad*2,TextureFormat.RGBA32,false);
            for(int y=0;y<texture.height;y++)for(int x=0;x<texture.width;x++)
            {
                float px=x-pad, py=y-pad;
                float dx=Mathf.Abs(px-w*.5f)-(w*.5f-radius);
                float dy=Mathf.Abs(py-h*.5f)-(h*.5f-radius);
                float dist=new Vector2(Mathf.Max(dx,0),Mathf.Max(dy,0)).magnitude+Mathf.Min(Mathf.Max(dx,dy),0)-radius;
                float shadowDy=Mathf.Abs(py+6-h*.5f)-(h*.5f-radius);
                float shadowDist=new Vector2(Mathf.Max(dx,0),Mathf.Max(shadowDy,0)).magnitude+Mathf.Min(Mathf.Max(dx,shadowDy),0)-radius;
                float shadow=raised?.22f*Mathf.Exp(-Mathf.Max(shadowDist,0)/4f):0;
                float alpha=Mathf.Clamp01(.5f-dist);
                float t=Mathf.Clamp01(py/h);
                Color fill=Color.Lerp(face*.88f,Color.Lerp(face,Color.white,.14f),t);
                // A restrained highlight on the upper edge and a soft lower lip.
                if(dist>-2 && dist<0) fill=Color.Lerp(fill,t>.5f?Color.white:face*.65f,.20f);
                float total=alpha+shadow*(1-alpha);
                Color c=total>0?(fill*alpha+Color.black*shadow*(1-alpha))/total:Color.clear;
                c.a=total;texture.SetPixel(x,y,c);
            }
            texture.Apply();softTextures[key]=texture;
        }
        GUI.DrawTexture(new Rect(r.x-pad,r.y-pad,r.width+pad*2,r.height+pad*2),texture);
    }
    void Button(string label,Rect r,bool primary=false)
    {
        Color face=primary?C(T.accent):C(T.panel);
        Color ink=Ink;
        float[] radii={28,44,24,34,46,24,36,30,40,26};
        SoftRect(r,face,Mathf.Min(r.height*.5f,radii[selected]));
        Text(label,r,36,ink,false,TextAnchor.MiddleCenter);
    }
    void OnGUI()
    {
        if(cam==null) return;
        GUI.matrix=Matrix4x4.Scale(new Vector3(Screen.width/1920f,Screen.height/1080f,1));
        Color muted=Ink;muted.a=.72f;
        int layout=T.layout;
        float x=layout==1?1260:120;
        if(layout==2)
        {
            Text("QUORIDOR",new Rect(0,76,1920,100),80,Ink,false,TextAnchor.MiddleCenter);
            Button("혼자 플레이",new Rect(510,820,430,88),true);
            Button("둘이 플레이",new Rect(980,820,430,88));
            Text("게임 방법",new Rect(620,954,200,48),32,muted,false,TextAnchor.MiddleCenter);
            Text("플레이 기록",new Rect(860,954,200,48),32,muted,false,TextAnchor.MiddleCenter);
            Text("종료",new Rect(1100,954,200,48),32,muted,false,TextAnchor.MiddleCenter);
        }
        else
        {
            float width=540;
            // Different panel treatments, with the same concise information hierarchy.
            if(selected==0 || selected==2 || selected==5)
            {
                SoftRect(new Rect(x-48,166,width+88,736),C(T.panel),36);
            }
            Text("QUORIDOR",new Rect(x,224,width,100),76,Ink,false,TextAnchor.MiddleCenter);
            Button("혼자 플레이",new Rect(x,397,width,92),true);
            Button("둘이 플레이",new Rect(x,515,width,92));
            Button("게임 방법",new Rect(x,659,254,70));
            Button("플레이 기록",new Rect(x+286,659,254,70));
            Text("종료",new Rect(x+143,790,254,50),32,muted,false,TextAnchor.MiddleCenter);
        }
    }
}
