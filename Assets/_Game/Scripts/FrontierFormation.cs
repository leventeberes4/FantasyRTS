using FantasyRTS.Simulation;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed partial class FrontierGame
{
    readonly List<int> stroke=new List<int>(DrawnArrangement.MaxPoints);
    Vector2 pressScreen;
    Vector3 pressPoint;
    int pressEnemy;
    DrawnArrangement previewArrangement;
    BattleOrder drawnOrder;

    void CancelStroke()
    {
        stroke.Clear();
        previewArrangement=null;
        drawnOrder=default;
    }

    void ClickOrder()
    {
        if(pressEnemy!=0) Order(Verb.Attack,target:pressEnemy);
        else Order(Verb.Move,point:pressPoint);
    }

    void FormationInput(Mouse mouse,Vector2 screen,Vector3 point,Ray ray)
    {
        if(mouse.rightButton.wasPressedThisFrame)
        {
            CancelStroke();
            pressScreen=screen;
            pressPoint=point;
            var hit=Pick(ray,false);
            pressEnemy=hit!=null && hit.owner!=player ? hit.id : 0;
            if(selected.Count<2) { ClickOrder(); return; }
            stroke.Add(DrawnArrangement.Pack(point.x,point.z));
        }
        if(stroke.Count==0) return;
        bool release=mouse.rightButton.wasReleasedThisFrame;
        if(!release && !mouse.rightButton.isPressed) { CancelStroke(); return; }
        if(previewArrangement==null && Vector2.Distance(screen,pressScreen)<7*Scale)
        {
            if(release) { ClickOrder(); CancelStroke(); }
            return;
        }
        int sample=DrawnArrangement.Pack(point.x,point.z);
        int last=stroke.Count-1;
        if(last==0 || stroke[last]!=sample || release)
        {
            if(last>0 && System.Numerics.Vector3.DistanceSquared(DrawnArrangement.Unpack(stroke[last-1]),
                DrawnArrangement.Unpack(sample))<.25f) stroke[last]=sample;
            else if(stroke[last]!=sample || last==0)
            {
                if(stroke.Count==DrawnArrangement.MaxPoints)
                {
                    for(int i=1;i<stroke.Count/2;i++) stroke[i]=stroke[2*i];
                    stroke.RemoveRange(stroke.Count/2,stroke.Count/2);
                }
                stroke.Add(sample);
            }
            drawnOrder=new BattleOrder{verb=Verb.Arrange,ids=selected.ToArray(),stroke=stroke.ToArray()};
            previewArrangement=DrawnArrangement.Plan(state,map,player,drawnOrder.ids,drawnOrder.stroke);
        }
        if(!release) return;
        message=previewArrangement.error;
        if(message.Length==0)
        {
            if(player==1) message=MatchOrder(1,drawnOrder);
            else session.Send(drawnOrder);
        }
        CancelStroke();
    }

    Vector2 FormationPixel(System.Numerics.Vector3 p)
    {
        var pixel=cam.WorldToScreenPoint(new Vector3(p.X,map.Elevation(p.X,p.Z)+.16f,p.Z));
        return new Vector2(pixel.x,Screen.height-pixel.y)/Scale;
    }

    void DrawFormation()
    {
        if(previewArrangement==null || Event.current.type!=EventType.Repaint) return;
        var line=previewArrangement.error.Length==0 ? new Color(.3f,1,.76f,.85f) : Amber;
        var original=GUI.matrix;
        var a=FormationPixel(DrawnArrangement.Unpack(stroke[0]));
        for(int i=1;i<stroke.Count;i++)
        {
            var b=FormationPixel(DrawnArrangement.Unpack(stroke[i]));
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg,a);
            Fill(new Rect(a.x,a.y-1,(b-a).magnitude,2),line);
            GUI.matrix=original;
            a=b;
        }
        for(int i=0;i<previewArrangement.positions.Length;i++)
        {
            var p=FormationPixel(previewArrangement.positions[i]);
            bool adjusted=previewArrangement.positions[i]!=previewArrangement.requested[i];
            if(adjusted)
            {
                var from=FormationPixel(previewArrangement.requested[i]);
                GUIUtility.RotateAroundPivot(Mathf.Atan2(p.y-from.y,p.x-from.x)*Mathf.Rad2Deg,from);
                Fill(new Rect(from.x,from.y-1,(p-from).magnitude,2),Amber);
                GUI.matrix=original;
            }
            Fill(new Rect(p.x-6,p.y-6,12,12),Ink);
            Fill(new Rect(p.x-4,p.y-4,8,8),previewArrangement.invalid[i] ? Color.red : adjusted ? Amber : Color.cyan);
        }
    }
}
