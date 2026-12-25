using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public sealed class FrontierMotion : MonoBehaviour
{
    PlayableGraph graph;
    AnimationMixerPlayable mixer;
    AnimationClip[] clips;
    int previous=-1;

    public void Setup(Animator animator,AnimationClip[] animations)
    {
        clips=animations;
        animator.applyRootMotion=false;
        graph=PlayableGraph.Create("Frontier troop");
        mixer=AnimationMixerPlayable.Create(graph,3);
        for (int i=0;i<3;i++)
        {
            var clip=AnimationClipPlayable.Create(graph,clips[i]);
            graph.Connect(clip,0,mixer,i);
            mixer.SetInputWeight(i,i==0 ? 1 : 0);
        }
        AnimationPlayableOutput.Create(graph,"Pose",animator).SetSourcePlayable(mixer);
        graph.Play();
    }

    public void Animate(bool moving,bool attacking)
    {
        int next=attacking ? 2 : moving ? 1 : 0;
        var active=mixer.GetInput(next);
        if (next!=previous || active.GetTime()>=clips[next].length) active.SetTime(0);
        previous=next;
        for (int i=0;i<3;i++)
            mixer.SetInputWeight(i,Mathf.Lerp(mixer.GetInputWeight(i),i==next ? 1 : 0,Time.deltaTime*14));
    }

    void OnDestroy() { if (graph.IsValid()) graph.Destroy(); }
}
