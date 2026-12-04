using UnityEditor;
using UnityEngine;

public static class AnimRebuild
{
    public static void Run()
    {
        AnimFixAvatar.Build();
        AnimProbe2.Run();
    }
}
