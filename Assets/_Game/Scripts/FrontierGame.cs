using System;
using System.Collections.Generic;
using System.Linq;
using FantasyRTS.Simulation;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using static FantasyRTS.Simulation.FrontierBattle;

public sealed partial class FrontierGame : MonoBehaviour
{
    [SerializeField] uint steamAppId=480;
    SimulationDriver driver;
    DevelopmentNavigation navigation;
    RtsCamera rig;
    Camera cam;
    FrontierSession session;
    FrontierBattle battle;
    BattleState state;
    FrontierView view;
    FrontierMap map;
    readonly FrontierSight sight=new FrontierSight(),guestSight=new FrontierSight();
    bool checking;
    int player=1;
    readonly HashSet<int> selected=new HashSet<int>();
    string endpoint="127.0.0.1", message="";
    Kind building;
    string placement="";
    Verb spell;
    Vector2 start;
    bool dragging;
    float Scale => Mathf.Min(Screen.width/1280f,Screen.height/720f);
    float W => Screen.width/Scale;
    float H => Screen.height/Scale;
    static readonly Color Ink=new Color(.045f,.075f,.105f,.94f);
    static readonly Color Amber=new Color(1,.79f,.39f);
    GUIStyle text,button;
    static readonly string[] Descriptions={"Humans, orcs and archers","Mages and Reavers","Dragons and Valkyries","Vein required   +9 gold/s","+5 essence/s","+300 gold capacity","+300 essence capacity","5 essence to 8 gold/s"};

    void Awake()
    {
#if PERF_001 || OPT_004 || NAV_004C
        enabled=false;
        return;
#else
        if (!enabled) return;
        driver=GetComponent<SimulationDriver>();
        driver.enabled=false;
        GetComponent<DevelopmentUnitSpawner>().enabled=false;
        GetComponent<UnitPresentation>().enabled=false;
        GetComponent<MoveCommandInput>().enabled=false;
        GetComponent<UnitSelection>().enabled=false;
        Application.runInBackground=true;
#endif
    }

    void Start()
    {
        checking=Array.IndexOf(Environment.GetCommandLineArgs(),"-frontierCheck")>=0;
        cam=Camera.main;
        rig=cam.GetComponent<RtsCamera>();
        navigation=FindFirstObjectByType<DevelopmentNavigation>();
        GameObject.Find("Scale and orientation")?.SetActive(false);
        GameObject.Find("Selection Ring")?.SetActive(false);
        rig.enabled=false;
#if UNITY_EDITOR
        if (UnityEditor.SessionState.GetBool("FrontierSolo",false))
        {
            UnityEditor.SessionState.EraseBool("FrontierSolo");
            StartBattle();
            return;
        }
#endif
        var args=Environment.GetCommandLineArgs();
        if (Array.IndexOf(args,"-frontierSolo")>=0) StartBattle();
        else if (Array.IndexOf(args,"-frontierHost")>=0) Online(true,false);
        else if (Array.IndexOf(args,"-frontierJoin")>=0) Online(false,false);
        if (Array.IndexOf(args,"-frontierCheck")>=0) StartCoroutine(CheckPlayer());
    }

    // Exercise the real two-player lobby, deployment, fog and mine orders.
    System.Collections.IEnumerator CheckPlayer()
    {
        float timeout=Time.realtimeSinceStartup+80;
        while(state==null && Time.realtimeSinceStartup<timeout) yield return null;
        if(state!=null && player==1) SubmitSetup(new BattleOrder{verb=Verb.StartMatch});
        while(state!=null && state.pregame && Time.realtimeSinceStartup<timeout) yield return null;
        bool ok=state!=null && !state.pregame && state.Find(player)!=null &&
            state.Find(3-player)==null && map.seed==state.seed && map.sites.Count==8;
        if(ok)
        {
            var p=map.sites[player-1].pos;
            Order(Verb.Build,Kind.Mine,point:new Vector3(p.X,0,p.Z));
            while(state.tick<350 && Time.realtimeSinceStartup<timeout) yield return null;
            ok=state.pieces.Exists(a=>a.owner==player && a.kind==Kind.Mine && a.work==0) &&
                (player!=1 || session==null || battle.state.pieces.Exists(a=>a.owner==2 && a.kind==Kind.Mine && a.work==0));
        }
        Debug.Log($"Frontier check player {player} passed={ok} seed={state?.seed} tick={state?.tick}");
        yield return new WaitForSecondsRealtime(2);
        Application.Quit(ok ? 0 : 1);
    }
    void Online(bool host,bool steam)
    {
        if (!host && steam && !ulong.TryParse(endpoint,out _)) { message="Enter the host's Steam ID"; return; }
        player=host ? 1 : 2;
        session=new FrontierSession
        {
            Connected=StartBattle,
            Received=(frame,notice) =>
            {
                if(frame.pregame)
                {
                    state=frame;
                    message=notice;
                    if(localMapError!="" || !string.IsNullOrEmpty(frame.deployment.mapError)) return;
                    if(frame.deployment.mapVersion!=FrontierMap.GeneratorVersion)
                        localMapError="Map version mismatch. Use the same game build.";
                    else if(map==null)
                    {
                        try { map=FrontierMap.Generate(frame.seed); }
                        catch(InvalidOperationException)
                        {
                            localMapError="Could not generate the host's map. Check game builds and rejoin.";
                        }
                    }
                    if(localMapError!="" && frame.deployment.mapVersion!=0)
                        SubmitSetup(new BattleOrder{verb=Verb.MapFailed});
                    return;
                }
                bool entering=state?.pregame==true;
                if (map!=null)
                {
                    foreach (var b in state.pieces)
                        if (b.Building && b.hp>0 && !(frame.Find(b.id)?.hp>0)) map.Block(b.Pos,2.4f,false);
                    foreach (var f in frame.fires)
                        if (f.Ash(frame.tick) && f.Area(map).kind==Landmark.Forest) map.Burn(f.site);
                    foreach (var b in frame.pieces)
                        if (b.Building && b.hp>0 && state.Find(b.id)==null) map.Block(b.Pos,2.4f,true);
                }
                state=frame;
                message=notice;
                if (view==null) Enter(FrontierMap.Generate(frame.seed));
                else if(entering) Home();
                sight.Update(state,player);
                view.UpdateFog(sight,state);
            },
            Command=order => setupHost!=null ? SetupCommand(2,order) : MatchOrder(2,order)
        };
        try { session.Open(host,steam,endpoint,steamAppId); }
        catch (Exception ex)
        {
            session.Dispose();
            session=null;
            player=1;
            message=ex.Message;
        }
    }

    void StartBattle()
    {
        map=FrontierMap.Generate(checking ? 1231755224 : UnityEngine.Random.Range(1,int.MaxValue));
        setupHost=new DeploymentHost(map,session==null);
        state=new BattleState{seed=map.seed,pregame=true,deployment=setupHost.setup};
        session?.Publish(state);
    }
    void BeginSimulation()
    {
        battle.HasSight=(owner,target)=>owner==2 && session==null ||
            (owner==1 ? sight : guestSight).Visible(target.x,target.z);
        state=sight.Frame(battle.state,battle.map,1);
        if(view==null) Enter(battle.map);
        else Home();
        driver.AfterMovement+=Tick;
        driver.enabled=true;
        PublishMatch();
    }

    void PublishMatch()
    {
        view.UpdateFog(sight,state);
        session?.Publish(guestSight.Frame(battle.state,map,2));
    }

    string MatchOrder(int owner,BattleOrder order)
    {
        if(battle==null) return "Waiting";
        if((order.verb==Verb.Attack || order.verb==Verb.Raise || order.verb==Verb.Salvage))
        {
            var target=battle.state.Find(order.target);
            if(target==null || !(owner==1 ? sight : guestSight).Visible(target.x,target.z))
                return "Target outside vision";
        }
        return battle.Order(owner,order);
    }

    void Enter(FrontierMap terrain)
    {
        map=terrain;
        navigation.UseBattlefield(map.grid);
        driver.Battlefield=map;
        view=new FrontierView(transform,map);
        rig.enabled=true;
        Home();
    }

    void Home()
    {
        var hero=state.Find(player);
        if (hero==null) return;
        Select(hero);
        rig.Focus(view.Position(hero),51);
    }

    void Tick()
    {
        if (state.winner!=0 || session?.failed==true) { driver.enabled=false; return; }
        battle.Step(session==null);
        if (battle.NavigationChanged)
        {
            battle.NavigationChanged=false;
            driver.RebuildRoutes();
        }
        state=sight.Frame(battle.state,map,1);
        if (state.tick%2==0 || state.winner!=0) PublishMatch();
    }

    void OnDestroy()
    {
        if (driver) driver.AfterMovement-=Tick;
        view?.Dispose();
        if(chart) Destroy(chart);
        session?.Dispose();
    }

    void Exit()
    {
        session?.Dispose();
        session=null;
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }

    void Order(Verb verb,Kind kind=Kind.None,int target=0,Vector3 point=default)
    {
        var cmd=new BattleOrder {ids=selected.ToArray(),verb=verb,kind=kind,target=target,x=point.x,z=point.z};
        if (player==1) message=MatchOrder(player,cmd);
        else session.Send(cmd);
    }

    void Cancel() { CancelStroke(); building=Kind.None; placement=""; spell=Verb.Move; dragging=false; view?.HidePreview(); }
    void Select(ArmyPiece a)
    {
        Cancel();
        selected.Clear();
        if (a!=null) selected.Add(a.id);
        message="";
    }

    ArmyPiece Pick(Ray ray,bool dead)
    {
        ArmyPiece best=null;
        float distance=float.MaxValue;
        foreach (var a in state.pieces)
        {
            if ((a.hp<=0)!=dead || dead && a.Building) continue;
            var center=view.Position(a)+Vector3.up*(a.Building ? 2 : 1);
            var bounds=new Bounds(center,Vector3.one*(a.Building ? 5 : a.kind==Kind.Hero || a.Air ? 4 : 2.6f));
            if (!bounds.IntersectRay(ray,out float d) || d>=distance) continue;
            distance=d;
            best=a;
        }
        return best;
    }

    static Rect DragRect(Vector2 a,Vector2 b) =>
        Rect.MinMaxRect(Mathf.Min(a.x,b.x),Mathf.Min(a.y,b.y),Mathf.Max(a.x,b.x),Mathf.Max(a.y,b.y));

    void LateUpdate()
    {
        if (state==null) return;
        if(state.pregame) { UpdateDeployment(); return; }
        selected.RemoveWhere(id => !(state.Find(id)?.hp>0));
        view.Render(state,selected,player);
        if (state.winner!=0 || session?.failed==true || Mouse.current==null) return;
        var key=Keyboard.current;
        if (key!=null && key.escapeKey.wasPressedThisFrame) Cancel();
        if (key!=null && key.spaceKey.wasPressedThisFrame) Home();
        var mouse=Mouse.current;
        var screen=mouse.position.ReadValue();
        Vector2 gui=new Vector2(screen.x,Screen.height-screen.y)/Scale;
        if (gui.x>=W-250 || gui.y<54 || gui.y>H-42)
        {
            CancelStroke();
            view.HidePreview();
            if (!mouse.leftButton.isPressed) dragging=false;
            return;
        }
        Ray ray=cam.ScreenPointToRay(screen);
        if (!new Plane(Vector3.up,0).Raycast(ray,out float d)) return;
        var point=ray.GetPoint(d);
        if(map.landscape!=null)
        {
            // Pick the first visible surface. Simulation orders stay planar.
            for(float travel=Mathf.Max(0,d-50/Mathf.Abs(ray.direction.y));travel<=d;travel+=.25f)
            {
                var sample=ray.GetPoint(travel);
                if(Mathf.Abs(sample.x)>100 || Mathf.Abs(sample.z)>100 ||
                    sample.y>map.Elevation(sample.x,sample.z)) continue;
                point=new Vector3(sample.x,0,sample.z);
                break;
            }
        }
        if (building!=Kind.None)
        {
            var pos=new System.Numerics.Vector3(point.x,0,point.z);
            placement=ValidatePlacement(state,map,player,state.Find(player),building,ref pos);
            point=new Vector3(pos.X,map.Elevation(pos.X,pos.Z),pos.Z);
            view.Preview(building,point,placement.Length==0);
        }
        if(mouse.rightButton.wasPressedThisFrame && (building!=Kind.None || spell!=Verb.Move))
        { Cancel(); return; }
        FormationInput(mouse,screen,point,ray);
        if(stroke.Count!=0) return;
        if (mouse.leftButton.wasPressedThisFrame)
        {
            if (building!=Kind.None)
            {
                if (placement.Length>0) return;
                Order(Verb.Build,building,point:point);
                if (key==null || !key.shiftKey.isPressed) Cancel();
                return;
            }
            if (spell==Verb.Burn) { Order(Verb.Burn,point:point); Cancel(); return; }
            if (spell!=Verb.Move) { Order(spell,target:Pick(ray,true)?.id ?? 0); Cancel(); return; }
            dragging=true;
            start=screen;
        }
        if (!dragging || !mouse.leftButton.wasReleasedThisFrame) return;
        dragging=false;
        bool add=key!=null && key.shiftKey.isPressed;
        if (!add) Select(null);
        if (Vector2.Distance(start,screen)<6)
        {
            var a=Pick(ray,false);
            if (a==null) return;
            if (!add || a.Building || a.owner!=player) Select(a);
            else selected.Add(a.id);
        }
        else
        {
            var box=DragRect(start,screen);
            foreach (var a in state.pieces)
            {
                if (a.owner!=player || a.Building || a.hp<=0) continue;
                var pos=cam.WorldToScreenPoint(view.Position(a)+Vector3.up);
                if (pos.z>0 && box.Contains(pos)) selected.Add(a.id);
            }
        }
    }

    static void Fill(Rect area,Color color)
    {
        GUI.color=color;
        GUI.DrawTexture(area,Texture2D.whiteTexture);
        GUI.color=Color.white;
    }

    void Label(float x,float y,float width,string title,int size,Color color)
    {
        text.fontSize=size;
        text.normal.textColor=color;
        GUI.Label(new Rect(x,y,width,size+10),title,text);
    }

    bool Button(float x,float y,float w,string title,bool active=false,float h=34)
    {
        GUI.backgroundColor=active ? new Color(.3f,.95f,.71f) : new Color(.42f,.57f,.69f);
        bool clicked=GUI.Button(new Rect(x,y,w,h),title,button);
        GUI.backgroundColor=Color.white;
        return clicked;
    }

    void OnGUI()
    {
        text??=new GUIStyle(GUI.skin.label) {alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold};
        button??=new GUIStyle(GUI.skin.button) {fontSize=14,fontStyle=FontStyle.Bold};
        var old=GUI.matrix;
        GUI.matrix=Matrix4x4.Scale(new Vector3(Scale,Scale,1));
        if (state==null) Menu();
        else if(state.pregame) DeploymentGUI();
        else Hud();
        GUI.matrix=old;
    }

    void Menu()
    {
        float x=W/2-210,y=H/2-200;
        Fill(new Rect(0,0,W,H),new Color(.04f,.08f,.1f,.68f));
        Fill(new Rect(x-22,y-24,464,448),Ink);
        Label(x,y,420,"FANTASY  RTS",36,Amber);
        Label(x,y+53,420,"THE MIRRORED FRONTIER",15,Color.white);
        if (session!=null)
        {
            Label(x,y+145,420,session.status,17,Amber);
            if (Button(x,y+225,420,"Back")) Exit();
            return;
        }
        if (Button(x,y+112,420,"Solo battle",true,44)) StartBattle();
        if (Button(x,y+176,205,"Host LAN")) Online(true,false);
        if (Button(x+215,y+176,205,"Host Steam")) Online(true,true);
        Label(x,y+226,420,"Host address or Steam ID",15,Color.white);
        endpoint=GUI.TextField(new Rect(x,y+257,420,37),endpoint,80,new GUIStyle(GUI.skin.textField){fontSize=18});
        if (Button(x,y+308,205,"Join LAN")) Online(false,false);
        if (Button(x+215,y+308,205,"Join Steam")) Online(false,true);
        Label(x-120,y+365,660,message,14,Amber);
    }

    void Hud()
    {
        float x=W-240;
        foreach (var a in state.pieces)
        {
            if (a.hp<=0) continue;
            Vector3 p=cam.WorldToScreenPoint(view.Position(a)+Vector3.up*(a.Building ? 5 : 3.5f));
            if (p.z<=0) continue;
            float px=p.x/Scale,py=H-p.y/Scale;
            Fill(new Rect(px-16,py,32,5),Ink);
            Fill(new Rect(px-15,py+1,30f*a.hp/a.Max,3),FrontierView.Team(a.owner));
            if (a.Building || a.kind==Kind.Hero) Label(px-60,py-23,120,a.kind.ToString(),13,Color.white);
        }
        DrawFormation();
        if (dragging && Mouse.current!=null)
        {
            var r=DragRect(start,Mouse.current.position.ReadValue());
            Fill(new Rect(r.x/Scale,H-r.yMax/Scale,r.width/Scale,r.height/Scale),new Color(.4f,.9f,.8f,.3f));
        }
        Fill(new Rect(0,0,W,54),Ink);
        Fill(new Rect(x-10,54,250,H-54),Ink);
        Fill(new Rect(0,H-42,x-10,42),Ink);
        Label(12,10,175,player==1 ? "AZURE" : "EMBER",20,FrontierView.Team(player));
        Label(185,10,240,$"Gold   {state.gold[player]} / {state.Cap(player,true)}",18,Amber);
        Label(430,10,260,$"Essence   {state.essence[player]} / {state.Cap(player,false)}",18,new Color(.87f,.62f,1));
        if (Button(x-202,10,176,"Hero   [Space]")) Home();
        if (Button(x,10,229,"Leave match")) { Exit(); return; }
        string hint=building!=Kind.None ? (placement.Length>0 ? placement : $"Queue {building}   /   Shift to place more   /   Right click cancels") :
            spell==Verb.Burn ? "Target a forest or field within 22 m" :
            spell!=Verb.Move ? "Click a gravestone within 14 m" :
            "WASD pan    Q/E rotate    Wheel zoom    Right-click move or attack    Right-drag formation";
        if(previewArrangement!=null)
        {
            hint=previewArrangement.error.Length==0 ? $"Release to arrange {previewArrangement.positions.Length} units    Adjusted in gold: {previewArrangement.corrections}    Esc cancels" : previewArrangement.error;
            message="";
        }
        Label(0,H-35,x-10,building!=Kind.None || spell!=Verb.Move || string.IsNullOrEmpty(message) ? hint : message,15,Amber);
        Panel(x);
        MiniMap(x+15,H-210);
        if (state.winner!=0 || session?.failed==true)
        {
            Fill(new Rect(W/2-200,H/2-90,400,180),Ink);
            Label(W/2-200,H/2-64,400,state.winner==0 ? "Disconnected" : state.winner==player ? "VICTORY" : "DEFEAT",32,Amber);
            if (Button(W/2-120,H/2+15,240,"Return to menu")) Exit();
        }
    }

    void MiniMap(float x,float y)
    {
        Rect rect=new Rect(x,y,200,200);
        Fill(rect,new Color(.2f,.34f,.23f));
        DrawChart(rect);
        foreach (var site in map.sites)
        {
            float r=site.radius;
            Color color=site.kind==Landmark.Vein ? Amber : site.kind==Landmark.Mountain ? Color.gray :
                site.kind==Landmark.Field ? new Color(.65f,.58f,.33f) : new Color(.06f,.23f,.16f);
            Fill(new Rect(x+100+site.pos.X-r,y+100-site.pos.Z-r,r*2,r*2),color);
        }
        foreach (var f in state.fires)
        {
            var site=f.Area(map);
            float r=site.radius;
            Fill(new Rect(x+100+site.pos.X-r,y+100-site.pos.Z-r,r*2,r*2),f.Ash(state.tick) ? Color.gray : new Color(1,.34f,.06f));
        }
        if(view.Fog) GUI.DrawTexture(rect,view.Fog);
        foreach (var a in state.pieces)
        {
            if (a.hp<=0) continue;
            float r=a.kind==Kind.Hero ? 4 : a.Building ? 3 : 2;
            Fill(new Rect(x+100+a.x-r,y+100-a.z-r,r*2,r*2),FrontierView.Team(a.owner));
        }
        var e=Event.current;
        if (e.type!=EventType.MouseDown || !rect.Contains(e.mousePosition)) return;
        var p=new Vector3(e.mousePosition.x-x-100,0,100+y-e.mousePosition.y);
        if (e.button==0) rig.Focus(p,57);
        else if (e.button==1) Order(Verb.Move,point:p);
        e.Use();
    }

    static string Cost(Kind k) => $"{Gold[(int)k]}g  {Essence[(int)k]}e";

    void Panel(float x)
    {
        var a=state.Find(selected.FirstOrDefault());
        if (a==null || selected.Count>1)
        {
            Label(x,80,230,selected.Count+" selected",18,Color.white);
            return;
        }
        Label(x,60,230,$"{a.kind}   {a.hp}/{a.Max}",17,FrontierView.Team(a.owner));
        if (a.owner!=player) return;
        if (a.work>0) { Label(x,98,230,"Building   "+Mathf.CeilToInt(a.work/20f)+" s",16,Amber); return; }
        int y=93;
        if (a.kind==Kind.Hero)
        {
            for (Kind k=Kind.Barracks;k<=Kind.Converter;k++)
            {
                if (Button(x,y,230,k+"    "+Cost(k),building==k,25)) { Cancel(); building=k; message=""; }
                Label(x,y+22,230,Descriptions[(int)k-(int)Kind.Barracks],12,Amber);
                y+=43;
            }
            if (a.builds.Count>0)
            {
                Label(x,y,230,$"{a.builds.Count} planned   /   {a.builds[0].kind} first",14,Amber);
                if (Button(x,y+26,230,"Cancel plans and refund")) { Cancel(); Order(Verb.Stop); }
            }
        }
        else if (a.kind==Kind.Mage || a.kind==Kind.Dragon)
        {
            if (Button(x,y,230,"Ignite land   12e",spell==Verb.Burn)) { spell=Verb.Burn; message=""; }
            Label(x,y+40,230,a.spell>0 ? $"Ready in {Mathf.CeilToInt(a.spell/20f)} s" : "Forest or field   /   22 m",14,Amber);
        }
        else if (a.kind==Kind.Reaver)
        {
            if (Button(x,y,230,"Raise ally   20e")) { spell=Verb.Raise; message=""; }
            if (Button(x,y+42,230,"Recover gold")) { spell=Verb.Salvage; message=""; }
            Label(x,y+90,230,a.spell>0 ? "Recovering" : "Ready",15,Amber);
        }
        else if (a.kind==Kind.Converter)
        {
            if (Button(x,y,230,a.paused ? "Resume conversion" : "Pause conversion")) Order(Verb.Toggle);
        }
        else if (a.Building)
        {
            for (Kind k=Kind.Human;k<=Kind.Valkyrie;k++)
            {
                if (!Produces(a.kind,k)) continue;
                Label(x,y,230,k+"    "+Cost(k),15,Amber);
                if (Button(x,y+27,111,"Queue one")) Order(Verb.Once,k);
                if (Button(x+118,y+27,112,a.repeatKind==k ? "Repeating" : "Repeat",a.repeatKind==k)) Order(Verb.Repeat,k);
                y+=72;
            }
            if (a.product!=Kind.None || a.queue.Count>0 || a.repeat)
            {
                Label(x,y,230,(a.product==Kind.None ? a.repeatKind : a.product)+"   "+(a.train==0 ? "Waiting for funds" : a.train==1 ? "Need space" : Mathf.CeilToInt(a.train/20f)+" s"),15,Amber);
                Label(x,y+26,230,$"Next ({a.queue.Count})   "+string.Join(", ",a.queue.Take(3)),13,Color.white);
                if (Button(x,y+58,230,"Cancel queue and refund")) Order(Verb.Stop);
            }
        }
    }
}

