using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Wire the new start flow to the original scene-authored settings UI, without restyling it.
public class SoftMainMenu : MonoBehaviour
{
    void Start()
    {
        var manager=GetComponent<MainMenuManager>();
        Button startTemplate=null, quit=null, rule=null, record=null;
        foreach(var button in FindObjectsOfType<Button>())
            for(int i=0;i<button.onClick.GetPersistentEventCount();i++)
            {
                string method=button.onClick.GetPersistentMethodName(i);
                if(method=="OnClickSetting") button.gameObject.SetActive(false);
                if(method=="OnClickPVE") startTemplate=button;
                if(method=="OnClickQuit") quit=button;
                if(method=="OnClickRule") rule=button;
                if(method=="OnClickRecord") record=button;
            }
        if(startTemplate!=null && quit!=null && rule!=null && record!=null)
        {
            var target=(RectTransform)quit.transform;
            var source=(RectTransform)rule.transform;
            var previous=(RectTransform)record.transform;
            target.anchorMin=source.anchorMin;target.anchorMax=source.anchorMax;target.pivot=source.pivot;
            target.sizeDelta=source.sizeDelta;
            target.anchoredPosition=new Vector2(source.anchoredPosition.x,source.anchoredPosition.y-(previous.anchoredPosition.y-source.anchoredPosition.y));
        }
        if(manager.settingPanel==null) return;
        var settings=manager.settingPanel.GetComponent<SettingsPanel>();
        if(settings==null) return;
        manager.settingPanel.SetActive(false);
        var difficulty=manager.settingPanel.transform.Find("DifficultyGroup");
        if(difficulty!=null)
        {
            settings.difficultyRoot=difficulty.gameObject;
            foreach(string name in new[]{"Option3","BeginnerSelect","NormalSelect","HardSelect"})
            {
                var item=manager.settingPanel.transform.Find(name);
                if(item!=null) item.SetParent(difficulty,true);
            }
        }
        if(startTemplate!=null)
        {
            var panelRect=(RectTransform)manager.settingPanel.transform;
            panelRect.sizeDelta=new Vector2(panelRect.sizeDelta.x,660);
            var start=Instantiate(startTemplate,manager.settingPanel.transform,false);
            start.name="StartMatch";
            var rect=(RectTransform)start.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
            rect.anchoredPosition=new Vector2(0,-300);rect.sizeDelta=new Vector2(240,44);
            start.onClick=new Button.ButtonClickedEvent();start.onClick.AddListener(settings.StartMatch);
            foreach(var label in start.GetComponentsInChildren<TMP_Text>(true)) {label.text="Start Game";label.fontSize=26;}
            foreach(var label in start.GetComponentsInChildren<Text>(true)) {label.text="Start Game";label.fontSize=26;}
        }
        manager.settingPanel.AddComponent<BoardSettingsStyle>().Build(settings);
        if (System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-blockMenuGallery") < 0)
            gameObject.AddComponent<BlockMenuDesignGallery>().InitializeLive(manager);
    }
}
