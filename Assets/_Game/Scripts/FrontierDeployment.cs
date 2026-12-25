using FantasyRTS.Simulation;
using UnityEngine;
using Position=System.Numerics.Vector3;

public sealed partial class FrontierGame
{
    DeploymentHost setupHost;
    float deadline,nextPublish;
    int editOwner,handle;
    Vector2 anchor;
    StartZone original,draft;
    Position? choice;
    Texture2D chart;
    string localMapError="";

    void DrawChart(Rect rect)
    {
        if(map.landscape==null) return;
        if(!chart)
        {
            var land=map.landscape;
            chart=new Texture2D(200,200,TextureFormat.RGBA32,false);
            var colors=new Color32[40000];
            Color32[] palette={new Color32(126,149,74,255),new Color32(38,80,54,255),
                new Color32(203,161,65,255),new Color32(126,119,107,255),new Color32(110,75,140,255),
                new Color32(66,98,86,255),new Color32(40,84,119,255)};
            for(int i=0;i<colors.Length;i++)
            {
                int j=(i%200)*200+199-i/200;
                colors[i]=land.road[j]>55 ? new Color32(195,165,113,255) :
                    palette[(int)(land.water[j] ? Biome.Water : land.map.biomes[j])];
            }
            chart.SetPixels32(colors);
            chart.Apply(false,true);
        }
        GUI.DrawTexture(rect,chart);
    }

    string SetupCommand(int owner,BattleOrder order)
    {
        if(deadline>0 && Time.realtimeSinceStartup>=deadline) return "Placement closed";
        string result=setupHost.Apply(owner,order);
        nextPublish=0;
        return result;
    }

    void SubmitSetup(BattleOrder order)
    {
        order.target=state.deployment.revision;
        if(player==1) message=SetupCommand(player,order);
        else session.Send(order);
    }

    void UpdateDeployment()
    {
        if(session?.failed==true) return;
        var setup=state.deployment;
        if(localMapError!="") return;
        if(setup.phase==DeploymentPhase.Loading && view==null && string.IsNullOrEmpty(setup.mapError))
        {
            var report=map.LoadReport();
            localMapError=setup.CheckMap(state.seed,report);
            if(localMapError!="")
            {
                SubmitSetup(report);
                return;
            }
            Enter(map);
            var zone=setup.zones[player];
            rig.Focus(new Vector3((zone.left+zone.right)/2,0,(zone.bottom+zone.top)/2),65);
            SubmitSetup(report);
        }
        if(player!=1) return;
        float now=Time.realtimeSinceStartup;
        if(setup.phase==DeploymentPhase.Placing)
        {
            if(deadline==0) deadline=now+10;
            setup.remaining=Mathf.Max(0,deadline-now);
            if(setup.remaining==0)
            {
                battle=new FrontierBattle(state.seed,GetComponent<UnitPresentation>().Registry,driver.Commands,
                    map,setupHost.positions[1],setupHost.positions[2]);
                setupHost=null;
                message="";
                BeginSimulation();
                return;
            }
        }
        if(session!=null && now>=nextPublish)
        {
            session.Publish(state);
            nextPublish=now+(setup.phase==DeploymentPhase.Placing ? .1f : 1);
        }
    }

    static Rect ZoneRect(Rect board,StartZone zone)
    {
        float s=board.width/200;
        return Rect.MinMaxRect(board.center.x+zone.left*s,board.center.y-zone.top*s,
            board.center.x+zone.right*s,board.center.y-zone.bottom*s);
    }

    static Vector2 Corner(Rect rect,int corner)=>new Vector2((corner&1)==0 ? rect.xMin : rect.xMax,
        (corner&2)==0 ? rect.yMin : rect.yMax);

    void EditZones(Rect board)
    {
        var e=Event.current;
        var zones=state.deployment.zones;
        if(e.type==EventType.MouseDown && e.button==0)
        {
            for(int i=1;i<=2;i++)
            {
                Rect box=ZoneRect(board,zones[i]);
                handle=-1;
                for(int c=0;c<4;c++)
                    if(Vector2.Distance(e.mousePosition,Corner(box,c))<14) handle=c;
                if(handle<0 && !box.Contains(e.mousePosition)) continue;
                editOwner=i;
                original=draft=zones[i];
                anchor=e.mousePosition;
                e.Use();
                break;
            }
        }
        if(editOwner==0) return;
        if(e.type==EventType.MouseDrag)
        {
            Vector2 d=(e.mousePosition-anchor)*(200/board.width);
            float x=Mathf.Round(d.x),z=Mathf.Round(-d.y);
            draft=original;
            if(handle<0)
            {
                x=Mathf.Clamp(x,-100-original.left,100-original.right);
                z=Mathf.Clamp(z,-100-original.bottom,100-original.top);
                draft.left+=x; draft.right+=x;
                draft.top+=z; draft.bottom+=z;
            }
            else
            {
                if((handle&1)==0) draft.left=Mathf.Clamp(original.left+x,-100,original.right-12);
                else draft.right=Mathf.Clamp(original.right+x,original.left+12,100);
                if((handle&2)==0) draft.top=Mathf.Clamp(original.top+z,original.bottom+12,100);
                else draft.bottom=Mathf.Clamp(original.bottom+z,-100,original.top-12);
            }
            e.Use();
        }
        if(e.type==EventType.MouseUp && e.button==0)
        {
            if(!draft.Equals(original)) SubmitSetup(new BattleOrder{verb=Verb.Zone,zone=draft,zoneOwner=editOwner});
            editOwner=0;
            e.Use();
        }
    }

    void DeploymentGUI()
    {
        var setup=state.deployment;
        bool lobby=setup.phase==DeploymentPhase.Lobby;
        bool placing=setup.phase==DeploymentPhase.Placing;
        float x=W/2-488,y=H/2-275;
        Rect board=new Rect(x,y,550,550);
        float panel=x+590;
        Fill(new Rect(0,0,W,H),new Color(.025f,.045f,.06f,.88f));
        Fill(new Rect(x-22,y-22,1020,594),Ink);
        if(session?.failed==true || localMapError!="" || !string.IsNullOrEmpty(setup.mapError))
        {
            Label(x,y+175,976,localMapError!="" ? localMapError :
                !string.IsNullOrEmpty(setup.mapError) ? setup.mapError : session.status,22,Amber);
            if(Button(panel,y+255,290,"Leave")) Exit();
            return;
        }
        bool manager=setup.CanEdit(player);
        if(lobby && manager) EditZones(board);
        else editOwner=0;
        Fill(board,new Color(.24f,.37f,.25f));
        DrawChart(board);
        float scale=board.width/200;
        Vector2 Pixel(Position p)=>board.center+new Vector2(p.X,-p.Z)*scale;
        foreach(var site in map.sites)
        {
            var p=Pixel(site.pos);
            float r=site.radius*scale;
            Color tint=site.kind==Landmark.Vein ? Amber : site.kind==Landmark.Mountain ? Color.gray :
                site.kind==Landmark.Forest ? new Color(.07f,.19f,.14f) : new Color(.59f,.55f,.29f);
            Fill(new Rect(p.x-r,p.y-r,2*r,2*r),tint);
        }
        for(int i=1;i<=2;i++)
        {
            if(!lobby && i!=player) continue;
            var zone=editOwner==i ? draft : setup.zones[i];
            var box=ZoneRect(board,zone);
            var color=FrontierView.Team(i);
            if(!zone.Valid(setup.zones[3-i])) color=Color.magenta;
            Fill(box,new Color(color.r,color.g,color.b,.32f));
            Fill(new Rect(box.x,box.y,box.width,3),color);
            Fill(new Rect(box.x,box.yMax-3,box.width,3),color);
            Fill(new Rect(box.x,box.y,3,box.height),color);
            Fill(new Rect(box.xMax-3,box.y,3,box.height),color);
            if(lobby && manager)
                for(int c=0;c<4;c++)
                    Fill(new Rect(Corner(box,c)-Vector2.one*6,Vector2.one*12),Color.white);
            if(lobby) Label(box.center.x-50,box.center.y-14,100,i==player ? "YOU" : "P"+i,15,Color.white);
        }
        var e=Event.current;
        if(placing && board.Contains(e.mousePosition))
        {
            Vector2 d=(e.mousePosition-board.center)/scale;
            var point=new Position(d.x,0,-d.y);
            bool valid=Deployment.Legal(map,setup.zones[player],point);
            Fill(new Rect(e.mousePosition-Vector2.one*5,Vector2.one*10),valid ? Color.green : Color.red);
            if(e.type==EventType.MouseDown && e.button==0)
            {
                if(valid)
                {
                    SubmitSetup(new BattleOrder{verb=Verb.Deploy,x=d.x,z=-d.y});
                    choice=point;
                }
                else message="Choose clear ground inside your zone.";
                e.Use();
            }
        }
        if(placing && choice.HasValue)
        {
            var p=Pixel(choice.Value);
            Fill(new Rect(p-Vector2.one*9,Vector2.one*18),Color.black);
            Fill(new Rect(p-Vector2.one*6,Vector2.one*12),Color.white);
        }
        Label(panel,y+18,380,lobby ? "STARTING ZONES" : "DEPLOY YOUR HERO",26,Amber);
        Label(panel,y+70,380,"PLAYER "+player,18,FrontierView.Team(player));
        if(lobby)
        {
            Label(panel,y+112,380,manager ? "Drag either zone. Resize at white corners." : "Waiting for the host to start.",15,Color.white);
            Label(panel,y+146,380,manager ? "Keep zones separate. Minimum 12 × 12 m." : "The host can grant editing access.",15,Color.white);
            for(int i=1;i<=2;i++)
            {
                var zone=setup.zones[i];
                string status=i==1 ? "Host" : session==null ? "AI" : setup.promoted ? "Manager" : "Guest";
                Label(panel,y+177+i*32,380,$"P{i}     {zone.right-zone.left:0} × {zone.top-zone.bottom:0} m     {status}",17,FrontierView.Team(i));
            }
            if(player==1 && session!=null && Button(panel+25,y+301,330,setup.promoted ? "Demote player 2" : "Promote player 2"))
                SubmitSetup(new BattleOrder{verb=Verb.Promote});
            if(player==1 && Button(panel+25,y+370,330,"Start game",true,46))
                SubmitSetup(new BattleOrder{verb=Verb.StartMatch});
        }
        else
        {
            Label(panel,y+141,380,placing ? Mathf.CeilToInt(setup.remaining)+" s" : "Loading battlefield…",38,Amber);
            Label(panel,y+232,380,"Click clear ground in your colored zone.",16,Color.white);
            Label(panel,y+270,380,"You can reposition until time runs out.",16,Color.white);
            Label(panel,y+345,380,choice.HasValue ? "White marker shows your choice" : "No choice yet. Auto-place at zero.",16,Amber);
        }
        Label(panel,y+430,380,message??"",14,Amber);
        if(Button(panel+25,y+492,330,"Leave")) Exit();
    }
}
