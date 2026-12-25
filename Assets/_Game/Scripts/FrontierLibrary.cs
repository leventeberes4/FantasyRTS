using System;
using UnityEngine;

// A small, explicit selection keeps demo scenes and unused pack assets out of the player.
public sealed class FrontierLibrary : ScriptableObject
{
    public GameObject[] models;
    public AnimationClip[] motion;
    public AudioClip[] audioClips;
    public Shader lit;
    public Shader particles;
    public GameObject Model(string key) => Array.Find(models,m=>m.name==key);
    public AudioClip Sound(string key) => Array.Find(audioClips,c=>c.name==key);
}
