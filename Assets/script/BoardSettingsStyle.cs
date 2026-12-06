using UnityEngine;
using UnityEngine.UI;

// Scene controls keep their settings logic; this component supplies the board-themed layout.
public class BoardSettingsStyle : MonoBehaviour
{
    SettingsPanel settings;
    RectTransform panel, start;
    Font font;
    readonly System.Collections.Generic.List<Toggle> choices = new System.Collections.Generic.List<Toggle>();
    readonly System.Collections.Generic.List<Image> faces = new System.Collections.Generic.List<Image>();
    Color cream = new Color32(243,234,218,255);
    Color charcoal = new Color32(44,47,49,255);
    Color wood = new Color32(190,128,69,255);
    public void Build(SettingsPanel target)
    {
        settings=target; panel=(RectTransform)transform;
        font=Font.CreateDynamicFontFromOSFont(new[]{"Hancom Gothic Bold","Malgun Gothic"},36);
        foreach(Transform child in transform) child.gameObject.SetActive(false);
        var oldImage=GetComponent<Image>(); if(oldImage!=null) {oldImage.sprite=null;oldImage.color=charcoal;}
        panel.anchorMin=panel.anchorMax=panel.pivot=new Vector2(.5f,.5f);panel.anchoredPosition=Vector2.zero;
        panel.sizeDelta=new Vector2(760,720);
        Frame(transform,760,720);
        Label(transform,"SettingTitle", "\uac8c\uc784 \uc124\uc815",48,38,560,64,38,TextAnchor.MiddleLeft);
        Action(transform,"Close", "\u00d7",648,44,64,56,settings.Close);
        Label(transform,"FirstLabel","\uc120\uacf5",48,122,664,38,26,TextAnchor.MiddleLeft);
        var firstGroup=gameObject.AddComponent<ToggleGroup>();
        settings.firstPlayer1Toggle=Choice(transform,"Player1","\ud50c\ub808\uc774\uc5b4 1",48,172,324,firstGroup);
        settings.firstPlayer2Toggle=Choice(transform,"Player2","\ud50c\ub808\uc774\uc5b4 2",388,172,324,firstGroup);
        Label(transform,"TimeLabel","\uc81c\ud55c \uc2dc\uac04 (\ubd84)",48,276,664,38,26,TextAnchor.MiddleLeft);
        Action(transform,"LessTime","\u2212",48,326,64,64,()=>ChangeTime(-1));
        var input=settings.playTimeInput;
        input.transform.SetParent(transform,false);input.transform.SetAsLastSibling();input.gameObject.SetActive(true);
        Place((RectTransform)input.transform,128,326,504,64);
        var image=input.GetComponent<Image>();image.sprite=null;image.color=new Color32(24,28,31,255);
        input.enabled=true; image.enabled=true;
        foreach(var graphic in input.GetComponentsInChildren<Graphic>(true)) graphic.enabled=true;
        Stretch(input.textViewport,12,4);
        Stretch(input.textComponent.rectTransform,0,0);
        input.textComponent.margin=Vector4.zero;
        input.textComponent.enableAutoSizing=false;
        input.textComponent.color=cream;input.textComponent.fontSize=30;input.textComponent.alignment=TMPro.TextAlignmentOptions.Center;
        input.contentType=TMPro.TMP_InputField.ContentType.IntegerNumber;input.characterLimit=2;
        input.selectionColor=new Color(.74f,.5f,.27f,.55f);
        Action(transform,"MoreTime","+",648,326,64,64,()=>ChangeTime(1));
        var difficulty=Rect("Difficulty",transform,0,428,760,150);
        settings.difficultyRoot=difficulty.gameObject;
        Label(difficulty,"DifficultyLabel","AI \ub09c\uc774\ub3c4",48,0,664,38,26,TextAnchor.MiddleLeft);
        var group=difficulty.gameObject.AddComponent<ToggleGroup>();
        settings.beginnerToggle=Choice(difficulty,"Beginner","\uc26c\uc6c0",48,50,210,group);
        settings.normalToggle=Choice(difficulty,"Normal","\ubcf4\ud1b5",275,50,210,group);
        settings.hardToggle=Choice(difficulty,"Hard","\uc5b4\ub824\uc6c0",502,50,210,group);
        start=(RectTransform)Action(transform,"StartMatch","\uac8c\uc784 \uc2dc\uc791",48,608,664,64,settings.StartMatch,true).transform;
        if(settings.blocker!=null)
        {
            var blocker=settings.blocker.GetComponent<Image>();
            if(blocker!=null)blocker.color=new Color(0,0,0,.6f);
        }
    }
    void ChangeTime(int delta)
    {
        int value; if(!int.TryParse(settings.playTimeInput.text,out value))value=GameSettings.PlayTimeMinutes;
        settings.playTimeInput.text=Mathf.Clamp(value+delta,1,60).ToString();
    }
    public void Layout(bool pve)
    {
        if(panel==null)return;
        panel.sizeDelta=new Vector2(760,pve?720:560);
        Place(start,48,pve?608:448,664,64);
        // PVE uses player 2 for AI. Keep saved turn IDs and move the corresponding controls.
        Place((RectTransform)settings.firstPlayer1Toggle.transform,pve?388:48,172,324,64);
        Place((RectTransform)settings.firstPlayer2Toggle.transform,pve?48:388,172,324,64);
        settings.firstPlayer1Toggle.GetComponentInChildren<Text>().text=pve?"\uc0ac\uc6a9\uc790":"\ud50c\ub808\uc774\uc5b4 1";
        settings.firstPlayer2Toggle.GetComponentInChildren<Text>().text=pve?"AI":"\ud50c\ub808\uc774\uc5b4 2";

    }
    void LateUpdate()
    {
        if(settings==null)return;
        Layout(settings.difficultyRoot.activeSelf);
        var canvas=GetComponentInParent<Canvas>().rootCanvas.transform as RectTransform;
        float scale=Mathf.Min(1,(canvas.rect.width-48)/760,(canvas.rect.height-48)/panel.sizeDelta.y);
        panel.localScale=Vector3.one*Mathf.Max(.1f,scale);
        for(int i=0;i<choices.Count;i++) faces[i].color=choices[i].isOn?new Color32(130,85,49,255):new Color32(71,75,76,255);
    }
    void OnDestroy(){if(font!=null)Destroy(font);}
    RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
    {
        var rect=new GameObject(name,typeof(RectTransform)).GetComponent<RectTransform>();rect.SetParent(parent,false);Place(rect,x,y,w,h);return rect;
    }
    void Stretch(RectTransform r,float horizontal,float vertical)
    {r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.pivot=new Vector2(.5f,.5f);r.offsetMin=new Vector2(horizontal,vertical);r.offsetMax=new Vector2(-horizontal,-vertical);r.localScale=Vector3.one;}
    void Place(RectTransform r,float x,float y,float w,float h)
    {r.anchorMin=r.anchorMax=r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);r.localScale=Vector3.one;}
    Image Solid(Transform parent,string name,float x,float y,float w,float h,Color color)
    {var img=Rect(name,parent,x,y,w,h).gameObject.AddComponent<Image>();img.color=color;img.raycastTarget=false;return img;}
    void Frame(Transform parent,float w,float h)
    {
        var shadow=Solid(parent,"Shadow",10,12,w,h,new Color(0,0,0,.5f));shadow.transform.SetAsFirstSibling();
        // Stretch borders so PVP can use the same frame at a shorter height.
        var body=Solid(parent,"Frame",-5,-5,w+10,h+10,new Color32(118,77,48,255));
        var r=body.rectTransform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=new Vector2(-5,-5);r.offsetMax=new Vector2(5,5);
        var fill=Solid(parent,"Panel",0,0,w,h,charcoal);r=fill.rectTransform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=r.offsetMax=Vector2.zero;
        r=shadow.rectTransform;r.anchorMin=Vector2.zero;r.anchorMax=Vector2.one;r.offsetMin=new Vector2(10,-12);r.offsetMax=new Vector2(10,-12);
        Solid(parent,"Highlight",0,0,w,4,wood);
        Solid(parent,"HeaderLine",48,108,664,2,new Color32(92,68,51,255));
    }
    void Label(Transform parent,string name,string value,float x,float y,float w,float h,int size,TextAnchor alignment=TextAnchor.MiddleCenter)
    {var label=Rect(name,parent,x,y,w,h).gameObject.AddComponent<Text>();label.font=font;label.text=value;label.fontSize=size;label.fontStyle=FontStyle.Bold;label.color=cream;label.alignment=alignment;label.alignByGeometry=true;label.raycastTarget=false;}
    Image Bevel(RectTransform root,float w,float h,bool primary)
    {
        Solid(root,"Shadow",4,5,w,h,new Color(0,0,0,.5f));
        var face=Solid(root,"Face",0,0,w,h,primary?new Color32(152,99,53,255):new Color32(71,75,76,255));face.raycastTarget=true;
        Solid(root,"Top",0,0,w,3,primary?new Color32(226,166,99,255):new Color32(130,134,131,255));
        Solid(root,"Bottom",0,h-4,w,4,new Color32(28,30,29,255));
        Solid(root,"Left",0,3,3,h-7,new Color(1,1,1,.18f));
        Solid(root,"Right",w-3,3,3,h-7,new Color(0,0,0,.3f));return face;
    }
    Button Action(Transform parent,string name,string text,float x,float y,float w,float h,UnityEngine.Events.UnityAction action,bool primary=false)
    {
        var root=Rect(name,parent,x,y,w,h);var face=Bevel(root,w,h,primary);var button=root.gameObject.AddComponent<Button>();button.targetGraphic=face;
        var colors=button.colors;colors.highlightedColor=new Color(1.15f,1.15f,1.15f);colors.pressedColor=new Color(.8f,.8f,.8f);button.colors=colors;
        button.onClick.AddListener(action);Label(root,"Label",text,0,0,w,h,30);return button;
    }
    Toggle Choice(Transform parent,string name,string text,float x,float y,float w,ToggleGroup group)
    {
        var root=Rect(name,parent,x,y,w,64);var face=Bevel(root,w,64,false);
        var toggle=root.gameObject.AddComponent<Toggle>();toggle.group=group;toggle.targetGraphic=face;
        toggle.graphic=Solid(root,"Selected",8,57,w-16,3,wood);toggle.isOn=false;
        Label(root,"Label",text,0,0,w,64,26);choices.Add(toggle);faces.Add(face);return toggle;
    }
}
