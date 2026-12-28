// Everything written over the desktop view: the room information for streams and the player's own texts.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using UnityEngine;

namespace UltimateMenu
{
    public sealed class GorillaTextOverlays : MonoBehaviour
    {
        const string Title="Texts.Title",Pref="MUM_TextOverlays";
        [Serializable] public sealed class Box
        {
            public bool room; // shows the room instead of a text of the player
            public string text="Texte";
            public bool letterOutline,visible=true,bold=true,background=true,outline=true,shadow=true;
            public float x=.25f,y=.25f,size=1f,textSize=1f,rounding=12f;
            public Color color=Color.white,bg=new Color(0,0,0,.7f),border=Color.white;
            [NonSerialized] internal GUIStyle style,edge;
            [NonSerialized] internal OverlayFrame frame;
            [NonSerialized] internal Vector2 position,target;
            [NonSerialized] internal bool positioned;
        }
        [Serializable] public sealed class Data{public List<Box> boxes=new List<Box>();}
        Data _data=new Data();
        int _selected=-1;
        bool _registered,_appearance;
        float _saveAt=-1;
        Box _drag;
        Vector2 _offset;
        // Room information, also written to a file for OBS.
        const string FolderName="GorillaStreams",FileName="overlay.txt",HiddenPref="MUM_StreamHidden";
        const int BoxesPerPage=6;
        string _roomText="",_exported,_exportPath;
        float _nextRoom;
        int _page,_shownPages=1;
        bool _hideRoom;
        bool Enabled=>MenuUI.Instance!=null&&MenuUI.Instance.IsModEnabled(Title);
        void Awake()
        {
            try{_data=Decode(MenuPrefs.GetString(Pref,"{}"));}
            catch(Exception e){Log.Err("Texts.Load",e);}
            if(_data.boxes==null)_data.boxes=new List<Box>();
            _data.boxes.RemoveAll(b=>b==null);
            _hideRoom=MenuPrefs.GetInt(HiddenPref,0)==1;
            if(!_data.boxes.Exists(b=>b.room))_data.boxes.Insert(0,OldRoomBox());
            try
            {
                string folder=Path.Combine(ReleaseUpdater.DataFolder,FolderName);
                Directory.CreateDirectory(folder);_exportPath=Path.Combine(folder,FileName);
            }
            catch(Exception e){Log.Err("Texts.Export",e);}
            foreach(var b in _data.boxes)
            {
                b.text=b.text??"";b.size=FiniteClamp(b.size,.5f,1.5f,1);b.textSize=FiniteClamp(b.textSize,.5f,1.25f,1);
                b.x=FiniteClamp(b.x,0,1,.25f);b.y=FiniteClamp(b.y,0,1,.25f);b.rounding=FiniteClamp(b.rounding,0,40,12);
            }
            if(_data.boxes.Count>0)_selected=0;
            Log.Info("Texts loaded: "+_data.boxes.Count+" box(es)");
        }
        // JsonUtility returned "{}" for this structure, so the boxes are stored with DataContractJsonSerializer (same as Profile.json). Colors are stored as RRGGBBAA text.
        [DataContract] sealed class Stored{[DataMember] public List<StoredBox> boxes;}
        [DataContract] sealed class StoredBox{[DataMember] public string text,color,bg,border;[DataMember] public bool room,letterOutline,visible,bold,background,outline,shadow;[DataMember] public float x,y,size,textSize,rounding;}
        static Color ParseColor(string hex,Color fallback)=>!string.IsNullOrEmpty(hex)&&ColorUtility.TryParseHtmlString("#"+hex,out Color c)?c:fallback;
        static string Encode(Data data)
        {
            var stored=new Stored{boxes=new List<StoredBox>()};
            foreach(var b in data.boxes)stored.boxes.Add(new StoredBox{room=b.room,letterOutline=b.letterOutline,text=b.text,color=ColorUtility.ToHtmlStringRGBA(b.color),bg=ColorUtility.ToHtmlStringRGBA(b.bg),border=ColorUtility.ToHtmlStringRGBA(b.border),visible=b.visible,bold=b.bold,background=b.background,outline=b.outline,shadow=b.shadow,x=b.x,y=b.y,size=b.size,textSize=b.textSize,rounding=b.rounding});
            using(var stream=new MemoryStream()){new DataContractJsonSerializer(typeof(Stored)).WriteObject(stream,stored);return Encoding.UTF8.GetString(stream.ToArray());}
        }
        static Data Decode(string json)
        {
            var data=new Data();
            if(string.IsNullOrEmpty(json))return data;
            Stored stored;
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(json)))stored=(Stored)new DataContractJsonSerializer(typeof(Stored)).ReadObject(stream);
            if(stored?.boxes==null)return data;
            foreach(var s in stored.boxes)if(s!=null)data.boxes.Add(new Box{room=s.room,letterOutline=s.letterOutline,text=s.text??"",color=ParseColor(s.color,Color.white),bg=ParseColor(s.bg,new Color(0,0,0,.7f)),border=ParseColor(s.border,Color.white),visible=s.visible,bold=s.bold,background=s.background,outline=s.outline,shadow=s.shadow,x=s.x,y=s.y,size=s.size,textSize=s.textSize,rounding=s.rounding});
            return data;
        }
        // The room box used to be a mod of its own: keep its look, its place and whether it was on.
        Box OldRoomBox()
        {
            Color Read(string key,Color fallback)=>ColorUtility.TryParseHtmlString(MenuPrefs.GetString(key,""),out Color c)?c:fallback;
            const string oldMod="MUM_ModEnabled_Stream.Title",thisMod="MUM_ModEnabled_"+Title;
            bool roomOn=MenuPrefs.GetInt(oldMod,0)==1,textsOn=MenuPrefs.GetInt(thisMod,0)==1;
            if(roomOn&&!textsOn){foreach(var b in _data.boxes)b.visible=false;MenuPrefs.SetInt(thisMod,1);}
            float size=FiniteClamp(MenuPrefs.GetFloat("MUM_StreamSize",1f),.5f,1.5f,1f);
            var bg=Read("MUM_StreamBgCol",Color.green);bg.a=FiniteClamp(MenuPrefs.GetFloat("MUM_StreamBgOpacity",1f),0,1,1);
            Dirty();
            return new Box{room=true,text="",visible=roomOn||!textsOn,size=size,
                textSize=FiniteClamp(MenuPrefs.GetFloat("MUM_StreamTextSize",1f),.5f,1.25f,1f),
                x=MenuPrefs.GetFloat("MUM_StreamX",10f)/Mathf.Max(1f,Screen.width-400f*size),y=MenuPrefs.GetFloat("MUM_StreamY",10f)/Mathf.Max(1f,Screen.height-100f*size),
                bold=MenuPrefs.GetInt("MUM_StreamBold",1)==1,background=MenuPrefs.GetInt("MUM_StreamBgOn",1)==1,outline=MenuPrefs.GetInt("MUM_StreamFrameOn",0)==1,
                shadow=MenuPrefs.GetInt("MUM_StreamFrameShadowOn",1)==1,letterOutline=MenuPrefs.GetInt("MUM_StreamOutlineOn",0)==1,rounding=MenuPrefs.GetFloat("MUM_StreamRounding",12f),
                color=Read("MUM_StreamTxtCol",Color.white),bg=bg,border=Read("MUM_StreamFrameColor",Color.white)};
        }
        string RoomText()
        {
            // Photon already knows the room and its players: nothing to search for in the scene.
            var room=Photon.Pun.PhotonNetwork.CurrentRoom;
            return I18n.T("Stream.Room")+" "+(room!=null?room.Name:I18n.T("Rooms.Menu"))+"\n"+I18n.T("Stream.Players")+" "+(room!=null?Mathf.Max(1,room.PlayerCount):1);
        }
        void UpdateRoom()
        {
            if(!Enabled){Export("");_nextRoom=0;return;}
            if(Time.unscaledTime<_nextRoom)return;
            _nextRoom=Time.unscaledTime+.5f;
            string info=RoomText();_roomText=_hideRoom?I18n.T("Stream.Hidden"):info;
            Export(_hideRoom?"":info);
        }
        void Export(string text)
        {
            if(text==_exported||string.IsNullOrEmpty(_exportPath))return;
            _exported=text;
            try{File.WriteAllText(_exportPath,text);}catch(Exception e){Log.Err("Texts.Export",e);}
        }
        static float FiniteClamp(float f,float min,float max,float fallback)=>float.IsNaN(f)||float.IsInfinity(f)?fallback:Mathf.Clamp(f,min,max);
        void Dirty(){_saveAt=Time.unscaledTime+.4f;}
        void Save()
        {
            _saveAt=-1;
            try{string json=Encode(_data);MenuPrefs.SetString(Pref,json);MenuPrefs.Save();Log.Info("Texts saved: "+_data.boxes.Count+" box(es), "+json.Length+" chars");}
            catch(Exception e){Log.Err("Texts.Save",e);}
        }
        void Update()
        {
            if(!_registered&&MenuUI.Instance!=null){MenuUI.Instance.RegisterPage(Title,DrawPage,MenuCategory.Stream);_registered=true;}
            if(!Enabled)_drag=null;
            UpdateRoom();
            foreach(var b in _data.boxes)if(b.positioned)
                b.position=Vector2.Lerp(b.position,b.target,1f-Mathf.Exp(-Time.unscaledDeltaTime/.045f));
            if(_saveAt>=0&&Time.unscaledTime>=_saveAt)Save();
        }
        static Vector2 Dimensions(Box b)=>new Vector2(Mathf.Min(Screen.width,400*b.size),Mathf.Min(Screen.height,100*b.size));
        Rect Bounds(Box b)
        {
            Vector2 size=Dimensions(b);
            b.target=new Vector2(b.x*Mathf.Max(0,Screen.width-size.x),b.y*Mathf.Max(0,Screen.height-size.y));
            if(!b.positioned){b.position=b.target;b.positioned=true;}
            b.position=new Vector2(Mathf.Clamp(b.position.x,0,Mathf.Max(0,Screen.width-size.x)),Mathf.Clamp(b.position.y,0,Mathf.Max(0,Screen.height-size.y)));
            return new Rect(b.position,size);
        }
        // Draws the configured text overlays in the desktop view.
        void OnGUI()
        {
            if(!Enabled||Screen.width<=0||Screen.height<=0)return;
            var ev=Event.current;
            bool blocked=MenuUI.Instance!=null&&MenuUI.Instance.ContainsScreenMenu(ev.mousePosition);
            if(ev.type==EventType.MouseDown&&ev.button==0&&!blocked)
                for(int i=_data.boxes.Count-1;i>=0;i--)
                {
                    var b=_data.boxes[i];if(!b.visible)continue;
                    Rect rect=Bounds(b);if(!rect.Contains(ev.mousePosition))continue;
                    _drag=b;_selected=i;_offset=ev.mousePosition-rect.position;ev.Use();break;
                }
            if(_drag!=null&&ev.type==EventType.MouseDrag)
            {
                Vector2 size=Dimensions(_drag);
                _drag.target=new Vector2(Mathf.Clamp(ev.mousePosition.x-_offset.x,0,Mathf.Max(0,Screen.width-size.x)),Mathf.Clamp(ev.mousePosition.y-_offset.y,0,Mathf.Max(0,Screen.height-size.y)));
                _drag.x=_drag.target.x/Mathf.Max(1,Screen.width-size.x);_drag.y=_drag.target.y/Mathf.Max(1,Screen.height-size.y);
                Dirty();ev.Use();
            }
            if(_drag!=null&&ev.type==EventType.MouseUp){_drag=null;Dirty();ev.Use();}
            if(ev.type!=EventType.Repaint)return;
            foreach(var b in _data.boxes)
            {
                if(!b.visible)continue;Rect rect=Bounds(b);
                if(b.style==null)b.style=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,wordWrap=true,richText=false,padding=new RectOffset(8,8,4,4)};
                b.style.font=UI.FontFor(b.bold);b.style.fontSize=Mathf.Max(8,Mathf.RoundToInt(25*b.size*b.textSize));
                if(b.shadow)UI.DrawRounded(new Rect(rect.x+3,rect.y+3,rect.width,rect.height),new Color(0,0,0,.35f),Mathf.RoundToInt(b.rounding*b.size));
                Rect inner=new Rect(rect.x+2,rect.y+2,Mathf.Max(1,rect.width-4),Mathf.Max(1,rect.height-4));
                if(b.background)UI.DrawRounded(rect,b.bg,Mathf.RoundToInt(b.rounding*b.size));
                if(b.outline){if(b.frame==null)b.frame=new OverlayFrame();b.frame.Draw(rect,b.rounding*b.size,2*b.size,b.border);}
                string shown=b.room?_roomText:b.text;
                if(b.letterOutline)
                {
                    if(b.edge==null)b.edge=new GUIStyle(b.style);
                    b.edge.font=b.style.font;b.edge.fontSize=b.style.fontSize;b.edge.normal.textColor=new Color(0,0,0,b.color.a);
                    float edge=1.5f*b.size;
                    for(int ox=-1;ox<=1;ox++)for(int oy=-1;oy<=1;oy++)
                        if(ox!=0||oy!=0)GUI.Label(new Rect(inner.x+ox*edge,inner.y+oy*edge,inner.width,inner.height),shown,b.edge);
                }
                b.style.normal.textColor=b.color;GUI.Label(inner,shown,b.style);
            }
        }
        static int Stamp(Box b)
        {
            unchecked{return b.text.GetHashCode()^b.visible.GetHashCode()^(b.bold.GetHashCode()<<1)^(b.background.GetHashCode()<<2)^(b.outline.GetHashCode()<<3)^(b.shadow.GetHashCode()<<4)^(b.letterOutline.GetHashCode()<<5)^b.size.GetHashCode()^b.textSize.GetHashCode()^b.rounding.GetHashCode()^b.color.GetHashCode()^b.bg.GetHashCode()^b.border.GetHashCode()^b.x.GetHashCode()^b.y.GetHashCode();}
        }
        string NameOf(Box b)
        {
            if(b.room)return I18n.T("Texts.RoomInfo");
            string name=b.text.Replace('\n',' ');if(name.Length>36)name=name.Substring(0,36)+"…";
            return name.Length>0?name:I18n.T("Texts.Text");
        }
        void DrawPage(MenuUI ui)
        {
            // 1) what is on the screen
            int pages=Mathf.Max(1,(_data.boxes.Count+BoxesPerPage-1)/BoxesPerPage);
            _page=Mathf.Clamp(_page,0,pages-1);
            Box removed=null;
            for(int i=_page*BoxesPerPage;i<Mathf.Min(_data.boxes.Count,(_page+1)*BoxesPerPage);i++)
            {
                if(ui.ChoiceRow(NameOf(_data.boxes[i]),_selected==i,!_data.boxes[i].room,out bool remove))_selected=i;
                if(remove)removed=_data.boxes[i];
            }
            if(Event.current.type==EventType.Layout)_shownPages=pages;
            if(_shownPages>1)_page=ui.PlaylistPager(Mathf.Min(_page,pages-1),pages);
            bool add=ui.Btn(I18n.T("Texts.Add"),ui.TA,Theme.Text);

            // 2) the selected one
            if(_selected>=0&&_selected<_data.boxes.Count)DrawBox(ui,_data.boxes[_selected]);

            // 3) streaming software
            ui.Space(4);
            ui.DrawExplorerButton(FolderName);
            ui.Label(I18n.T("Texts.Obs"),Theme.Dim,9);

            // One row more or less: done before the next drawing.
            if(removed!=null)ui.Later(()=>
            {
                int at=_data.boxes.IndexOf(removed);if(at<0)return;
                removed.frame?.Dispose();if(_drag==removed)_drag=null;
                _data.boxes.RemoveAt(at);
                if(_selected>at)_selected--;else if(_selected==at)_selected=Mathf.Min(at,_data.boxes.Count-1);
                Dirty();
            });
            else if(add)ui.Later(()=>
            {
                _data.boxes.Add(new Box{text=I18n.T("Texts.Text")+" "+_data.boxes.Count});
                _selected=_data.boxes.Count-1;_page=_selected/BoxesPerPage;Dirty();
            });
        }
        void DrawBox(MenuUI ui,Box box)
        {
            int before=Stamp(box);
            ui.Section(NameOf(box));
            ui.BeginCard();
            box.visible=ui.Toggle(I18n.T("Stream.Show"),box.visible);
            if(box.room)
            {
                bool hide=ui.Toggle(I18n.T("Texts.HideRoom"),_hideRoom);
                if(hide!=_hideRoom){_hideRoom=hide;MenuPrefs.SetInt(HiddenPref,hide?1:0);_nextRoom=0;}
            }
            else box.text=ui.TextField(box.text);
            box.size=ui.Slider(I18n.T("Stream.Size"),box.size,.5f,1.5f,"0.00x");
            GUILayout.BeginHorizontal();
            if(ui.Btn(I18n.T("Stream.CenterHorizontal"),ui.TB3,Theme.Text))box.x=.5f;
            GUILayout.Space(8f*UI.Scale);
            if(ui.Btn(I18n.T("Stream.CenterVertical"),ui.TB3,Theme.Text))box.y=.5f;
            GUILayout.EndHorizontal();
            ui.Label(I18n.T("Texts.DragHint"),Theme.Dim,9);
            ui.EndCard();
            ui.ExpandableSection(I18n.T("Texts.Appearance"),"",ref _appearance,()=>
            {
                ui.ColorPickerHSV(ref box.color,I18n.T("Stream.TextColor"));
                box.textSize=ui.Slider(I18n.T("Texts.FontSize"),box.textSize,.5f,1.25f,"0.00x");
                box.bold=ui.Toggle(I18n.T("Core.bold_text_label"),box.bold);
                box.letterOutline=ui.Toggle(I18n.T("Texts.Outline"),box.letterOutline);
                box.background=ui.Toggle(I18n.T("Stream.Background"),box.background);
                if(box.background)
                {
                    float alpha=box.bg.a;
                    ui.ColorPickerHSV(ref box.bg,I18n.T("Stream.BgColor"));
                    box.bg.a=ui.Slider(I18n.T("Stream.Opacity"),alpha,0,1,"0.00");
                }
                box.outline=ui.Toggle(I18n.T("Stream.Frame"),box.outline);
                if(box.outline)ui.ColorPickerHSV(ref box.border,I18n.T("Stream.FrameColor"));
                box.shadow=ui.Toggle(I18n.T("Stream.FrameShadow"),box.shadow);
                box.rounding=ui.Slider(I18n.T("Stream.Rounding"),box.rounding,0,40,"0");
            });
            if(before!=Stamp(box))Dirty();
        }
        void OnDisable(){_drag=null;if(_saveAt>=0)Save();}
        void OnApplicationQuit(){if(_saveAt>=0)Save();Export("");}
        void OnDestroy(){if(_saveAt>=0)Save();foreach(var b in _data.boxes)b.frame?.Dispose();}
    }
}
