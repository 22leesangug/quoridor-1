using System;
using System.IO;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Shared renderer for the selected live menu and opt-in concept captures.
public class BlockMenuDesignGallery : MonoBehaviour
{
    MainMenuManager liveManager;
    Camera backdropCamera;
    int lastWidth, lastHeight;
    public bool IsLive => liveManager != null;
    public void InitializeLive(MainMenuManager manager) { liveManager = manager; }
    public void InvokeMenuAction(int index)
    {
        if (!IsLive || liveManager.settingPanel.activeSelf || MenuPagesUI.AnyOverlayOpen) return;
        switch(index)
        {
            case 0: liveManager.OnClickPVE(); break;
            case 1: liveManager.OnClickPVP(); break;
            case 2: OnlineLobbyUI.OpenFromMenu(); break;
            case 3: MenuPagesUI.Open(MenuPagesUI.Page.Record); break; // 메뉴 위에 뜨는 창 (설정 창과 같은 틀)
            case 4: MenuPagesUI.Open(MenuPagesUI.Page.Rule); break;
            case 5: liveManager.OnClickQuit(); break;
        }
    }
    void Update()
    {
        if (backdropCamera != null && (lastWidth != Screen.width || lastHeight != Screen.height))
            FitBackground(backdropCamera);
    }
    void OnDestroy()
    {
        if (stage != null) Destroy(stage);
        foreach (var material in materials) if (material != null) Destroy(material);
        if (font != null) Destroy(font);
    }
    int design;
    string output;
    GameObject stage;
    Font font;
    readonly List<Material> materials=new List<Material>();
    readonly string[] faces={"525452","A86C3B","292B30","D8C6A6","70403D","3D4146","96582F","343B40","58312E","77736B"};
    readonly string[] accents={"D79852","E8B56C","C87B3C","71442E","CF9557","D18A46","F2C17C","B57748","DF9D55","C9985E"};
    static readonly Dictionary<char,string[]> letters=new Dictionary<char,string[]>{
        {'Q',new[]{"01110","11011","11011","11011","11011","01110","00011"}},
        {'U',new[]{"11011","11011","11011","11011","11011","11011","01110"}},
        {'O',new[]{"01110","11011","11011","11011","11011","11011","01110"}},
        {'R',new[]{"11110","11011","11011","11110","11100","11010","11011"}},
        {'I',new[]{"11111","00100","00100","00100","00100","00100","11111"}},
        {'D',new[]{"11110","11011","11011","11011","11011","11011","11110"}}
    };
    Color Hex(string value){Color c;ColorUtility.TryParseHtmlString("#"+value,out c);return c;}
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        var args=Environment.GetCommandLineArgs();int i=Array.IndexOf(args,"-blockMenuGallery");
        if(i<0 || i+1>=args.Length)return;
        new GameObject("Block menu concepts").AddComponent<BlockMenuDesignGallery>().output=args[i+1];
    }
    IEnumerator Start()
    {
        if (IsLive)
        {
            font=Font.CreateDynamicFontFromOSFont(new[]{"Hancom Gothic Bold","Malgun Gothic"},36);
            var settings=liveManager.settingPanel.GetComponent<SettingsPanel>();
            foreach (var graphic in FindObjectsOfType<UnityEngine.UI.Graphic>(true))
            {
                if (graphic.transform.IsChildOf(liveManager.settingPanel.transform)) continue;
                if (settings.blocker != null && graphic.transform.IsChildOf(settings.blocker.transform)) continue;
                graphic.enabled=false;
                graphic.raycastTarget=false;
            }
            foreach(var camera in FindObjectsOfType<Camera>()) camera.enabled=false;
            foreach(var button in FindObjectsOfType<UnityEngine.UI.Button>(true))
                if(!button.transform.IsChildOf(liveManager.settingPanel.transform)) button.interactable=false;
            foreach(var light in FindObjectsOfType<Light>()) light.enabled=false;
            BuildStage();
            yield break;
        }
        foreach(var root in SceneManager.GetActiveScene().GetRootGameObjects())if(root!=gameObject)root.SetActive(false);
        font=Font.CreateDynamicFontFromOSFont(new[]{"Hancom Gothic Bold","Malgun Gothic"},36);
        Screen.SetResolution(1920,1080,false);QualitySettings.antiAliasing=8;
        yield return new WaitForSecondsRealtime(.5f);Directory.CreateDirectory(output);
        for(design=0;design<10;design++)
        {
            BuildStage();yield return new WaitForSecondsRealtime(.35f);yield return new WaitForEndOfFrame();
            var image=ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(Path.Combine(output,(design+1).ToString("00")+".png"),image.EncodeToPNG());Destroy(image);
            Debug.Log("BLOCK_MENU_CAPTURE: "+(design+1));
        }
        design=0;Application.Quit();
    }
    Material Mat(string hex,float smooth=.15f)
    {
        var m=new Material(Shader.Find("Standard"));m.color=Hex(hex);m.SetFloat("_Glossiness",smooth);materials.Add(m);return m;
    }
    void Shape(PrimitiveType type,Vector3 position,Vector3 scale,Material material)
    {
        var g=GameObject.CreatePrimitive(type);g.transform.SetParent(stage.transform,false);g.transform.position=position;g.transform.localScale=scale;
        g.GetComponent<Renderer>().sharedMaterial=material;Destroy(g.GetComponent<Collider>());
    }
    void BuildStage()
    {
        if(stage!=null)Destroy(stage);foreach(var m in materials)Destroy(m);materials.Clear();stage=new GameObject("Quoridor board backdrop");
        var cameraObject=new GameObject("Preview camera");cameraObject.transform.SetParent(stage.transform);var cam=cameraObject.AddComponent<Camera>();
        cam.backgroundColor=Hex(design==3?"8C8070":"292522");cam.clearFlags=CameraClearFlags.SolidColor;cam.orthographic=true;
        Vector3[] views={new Vector3(7,12,-16),new Vector3(0,10,-17),new Vector3(-6,14,-16),new Vector3(0,17,-14),new Vector3(8,11,-15)};
        Vector3 focus=new Vector3((design%3-1)*.25f,0,(design%2==0?-.2f:.2f));
        cam.transform.position=views[design%5]+focus;cam.transform.LookAt(focus);
        backdropCamera=cam; FitBackground(cam);
        var sunObject=new GameObject("Warm key");sunObject.transform.SetParent(stage.transform);var sun=sunObject.AddComponent<Light>();
        sun.type=LightType.Directional;sun.intensity=1.1f;sun.shadows=LightShadows.Soft;sun.shadowStrength=.65f;sun.transform.rotation=Quaternion.Euler(48,-25,0);
        RenderSettings.ambientMode=UnityEngine.Rendering.AmbientMode.Flat;RenderSettings.ambientLight=new Color(.36f,.33f,.3f);
        Material baseMat=Mat("693638"),tile=Mat("171D22"),wall=Mat("C17A3C"),cream=Mat("C6B78A",.3f),orange=Mat("BD7333",.3f);
        Shape(PrimitiveType.Cube,new Vector3(0,-.9f,0),new Vector3(80,.2f,80),Mat(design==3?"948676":"36312B"));
        Shape(PrimitiveType.Cube,new Vector3(0,-.35f,0),new Vector3(11.5f,.65f,14.7f),baseMat);
        for(int x=0;x<9;x++)for(int y=0;y<9;y++)Shape(PrimitiveType.Cube,new Vector3((x-4)*1.1f,.08f,(y-4)*1.1f),new Vector3(.94f,.16f,.94f),tile);
        for(int i=0;i<10;i++)for(int side=-1;side<=1;side+=2)Shape(PrimitiveType.Cube,new Vector3((i-4.5f)*1.08f,.7f,side*6.1f),new Vector3(.16f,1.4f,1.95f),wall);
        Shape(PrimitiveType.Cube,new Vector3(-1.65f,.7f,-.55f),new Vector3(2.03f,1.4f,.16f),wall);
        Shape(PrimitiveType.Cube,new Vector3(1.65f,.7f,1.65f),new Vector3(.16f,1.4f,2.03f),wall);
        Pawn(new Vector3(-2.2f,.2f,-2.2f),orange);Pawn(new Vector3(2.2f,.2f,2.2f),cream);
    }
    void FitBackground(Camera cam)
    {
        lastWidth=Screen.width; lastHeight=Screen.height;
        // Fill the entire frame with the playable grid, cropping the outer board naturally.
        // Test viewport corners against the board plane instead of guessing a zoom by aspect ratio.
        cam.orthographicSize=4;
        Plane boardPlane=new Plane(Vector3.up,new Vector3(0,.16f,0));
        for(int attempt=0;attempt<120;attempt++)
        {
            bool filled=true;
            for(int x=0;x<=1;x++)for(int y=0;y<=1;y++)
            {
                Ray ray=cam.ViewportPointToRay(new Vector3(x,y,0));float distance;
                if(!boardPlane.Raycast(ray,out distance)){filled=false;continue;}
                Vector3 hit=ray.GetPoint(distance);
                filled &= Mathf.Abs(hit.x)<4.78f && Mathf.Abs(hit.z)<4.78f;
            }
            if(filled)break;
            cam.orthographicSize*=.975f;
        }
    }
    void Pawn(Vector3 p,Material m)
    {
        Shape(PrimitiveType.Cylinder,p,new Vector3(.65f,.11f,.65f),m);
        Shape(PrimitiveType.Cylinder,p+Vector3.up*.28f,new Vector3(.39f,.23f,.39f),m);
        Shape(PrimitiveType.Sphere,p+Vector3.up*.64f,Vector3.one*.5f,m);
    }
    void Box(Rect r,Color c){GUI.color=c;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=Color.white;}
    void Text(string text,Rect r,int size,Color color)
    {
        var style=new GUIStyle(GUI.skin.label){font=font,fontSize=size,alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold,padding=new RectOffset(0,0,0,0),contentOffset=Vector2.zero};style.normal.textColor=color;
        GUI.Label(new Rect(r.x+2,r.y+3,r.width,r.height),text,new GUIStyle(style){normal={textColor=new Color(0,0,0,.65f)}});
        GUI.Label(r,text,style);
    }
    void Logo(float x,float y,float pixel)
    {
        string text="QUORIDOR";Color face=Hex(design==3?"F8E8C9":design==4?"D99D60":"DBD6C9");
        for(int layer=2;layer>=0;layer--)
        for(int letter=0;letter<text.Length;letter++)for(int row=0;row<7;row++)for(int col=0;col<5;col++)
        {
            if(letters[text[letter]][row][col]=='0')continue;
            var r=new Rect(x+(letter*6+col)*pixel+layer*4,y+row*pixel+layer*7,pixel+.2f,pixel+.2f);
            Box(r,layer==2?Hex("181716"):layer==1?Hex("6C5040"):face);
            if(layer==0){Box(new Rect(r.x,r.y,pixel,2),Color.Lerp(face,Color.white,.5f));Box(new Rect(r.x,r.y+pixel-2,pixel,2),face*.72f);}
        }
    }
    void Button(string label,Rect r,bool primary=false)
    {
        var face=Hex(faces[design]);var accent=Hex(accents[design]);
        if(IsLive && r.Contains(Event.current.mousePosition)) face=Color.Lerp(face,Color.white,.16f);
        Box(new Rect(r.x+6,r.y+8,r.width,r.height),new Color(0,0,0,.5f));
        Box(r,Hex("191817"));var inner=new Rect(r.x+4,r.y+4,r.width-8,r.height-8);Box(inner,face);
        Box(new Rect(inner.x,inner.y,inner.width,4),Color.Lerp(face,Color.white,.4f));
        Box(new Rect(inner.x,inner.y,4,inner.height),Color.Lerp(face,Color.white,.25f));
        Box(new Rect(inner.x,inner.y+inner.height-5,inner.width,5),face*.48f);
        Box(new Rect(inner.x+inner.width-5,inner.y,5,inner.height),face*.55f);
        if(design==1||design==6)for(int i=0;i<3;i++)Box(new Rect(inner.x+8,inner.y+18+i*18,inner.width-16,1),new Color(0,0,0,.12f));
        if(design==2||design==5||design==9)for(int i=1;i<r.width/70;i++)Box(new Rect(inner.x+i*70,inner.y+6,1,inner.height-12),new Color(0,0,0,.12f));
        if(primary){Box(new Rect(r.x+4,r.y+4,5,r.height-8),accent);Box(new Rect(r.x+r.width-9,r.y+4,5,r.height-8),accent);}
        if(design==4||design==7)foreach(float side in new[]{r.x+17,r.x+r.width-23}){Box(new Rect(side,r.y+16,6,6),accent);Box(new Rect(side,r.y+r.height-22,6,6),accent);}
        Text(label,r,32,design==3?Hex("30261E"):Hex("F3EADA"));
    }
    void OnGUI()
    {
        if(stage==null || (IsLive && (liveManager.settingPanel.activeSelf || MenuPagesUI.AnyOverlayOpen)))return;
        var previousMatrix=GUI.matrix;
        float scale=Mathf.Min(Screen.width/1920f,Screen.height/1080f);
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1920*scale)/2,(Screen.height-1080*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));
        Box(new Rect(0,0,1920,1080),new Color(0,0,0,design==3?.12f:.22f));
        bool left=design==5||design==6,right=design==7;
        if(left||right)
        {
            float x=right?1190:90;
            Box(new Rect(x-30,110,660,860),new Color(.07f,.055f,.05f,.72f));
            Box(new Rect(x-30,110,660,7),Hex(accents[design]));Logo(x+4,165,12.6f);
            Button("AI와 플레이",new Rect(x,365,600,88),true);Button("친구와 플레이",new Rect(x,477,600,88));
            Button("플레이 기록",new Rect(x,589,600,88));Button("게임 방법",new Rect(x,701,600,88));Button("종료",new Rect(x,813,600,88));
        }
        else
        {
            Logo(513,102,19);
            if(design==2||design==4) {Box(new Rect(540,310,840,662),new Color(.09f,.065f,.055f,.76f));Box(new Rect(540,310,840,6),Hex(accents[design]));}
            if(design==8)
            {
                Button("AI와 플레이",new Rect(470,490,470,132),true);Button("친구와 플레이",new Rect(980,490,470,132),true);
                Button("플레이 기록",new Rect(470,662,470,82));Button("게임 방법",new Rect(980,662,470,82));Button("종료",new Rect(710,792,500,82));
            }
            else if(design==3||design==9)
            {
                Button("AI와 플레이",new Rect(580,390,760,92),true);Button("친구와 플레이",new Rect(580,514,760,92));
                Button("플레이 기록",new Rect(580,656,364,82));Button("게임 방법",new Rect(976,656,364,82));Button("종료",new Rect(580,786,760,82));
            }
            else
            {
                // 실제 메뉴에는 온라인 플레이가 하나 더 들어간다 (시안 캡처는 원래 5개 그대로)
                string[] labels=IsLive?new[]{"AI와 플레이","친구와 플레이","온라인 플레이","플레이 기록","게임 방법","종료"}
                    :new[]{"AI와 플레이","친구와 플레이","플레이 기록","게임 방법","종료"};
                float step=IsLive?102:114, height=IsLive?82:86;
                for(int i=0;i<labels.Length;i++)
                {
                    var rect=new Rect(590,350+i*step,740,height);
                    Button(labels[i],rect,i==0);
                    if(IsLive && GUI.Button(rect,GUIContent.none,GUIStyle.none)) InvokeMenuAction(i);
                }
            }
        }
        GUI.matrix=previousMatrix;
    }
}
