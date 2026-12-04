using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

public static class AnimFix
{
    static AnimationClip Clip(string name)
    {
        AnimationClip c = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/AnimationClip/" + name + ".anim");
        if (c == null) Debug.LogError("ANIMFIX missing clip " + name);
        return c;
    }

    static AnimatorState AddState(AnimatorController c, AnimatorStateMachine sm, string name, Motion motion)
    {
        AnimatorState s = sm.AddState(name);
        s.motion = motion;
        return s;
    }

    static void Cond(AnimatorStateTransition t, AnimatorConditionMode mode, float v, string p)
    {
        t.hasExitTime = false;
        t.duration = 0.08f;
        t.AddCondition(mode, v, p);
    }

    public static void Run()
    {
        FixPlayer();
        FixMenu();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("ANIMFIX done");
    }

    static void FixPlayer()
    {
        string path = "Assets/AnimatorController/PlayerController.controller";
        AnimatorController c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (c == null) { Debug.LogError("ANIMFIX player controller missing"); return; }

        while (c.layers.Length > 0) c.RemoveLayer(0);

        AnimatorControllerLayer baseLayer = new AnimatorControllerLayer();
        baseLayer.name = "Base Layer";
        baseLayer.defaultWeight = 1f;
        baseLayer.stateMachine = new AnimatorStateMachine();
        baseLayer.stateMachine.name = "Base Layer";
        c.AddLayer(baseLayer);
        AssetDatabase.AddObjectToAsset(baseLayer.stateMachine, c);

        AnimatorStateMachine sm = baseLayer.stateMachine;
        AnimatorState idle = AddState(c, sm, "Idle", Clip("Idle"));
        AnimatorState run = AddState(c, sm, "Run", Clip("Run"));
        AnimatorState back = AddState(c, sm, "RunBack", Clip("Run"));
        AnimatorState jump = AddState(c, sm, "Jump", Clip("Jump"));
        AnimatorState dead = AddState(c, sm, "Dead", Clip("Dead_01"));
        back.speed = -1f;
        sm.defaultState = idle;

        Cond(idle.AddTransition(run), AnimatorConditionMode.Greater, 0.15f, "Move");
        Cond(run.AddTransition(idle), AnimatorConditionMode.Less, 0.15f, "Move");
        Cond(idle.AddTransition(back), AnimatorConditionMode.Less, -0.15f, "Move");
        Cond(back.AddTransition(idle), AnimatorConditionMode.Greater, -0.15f, "Move");
        AnimatorState[] ground = { idle, run, back };
        for (int i = 0; i < ground.Length; i++)
            Cond(ground[i].AddTransition(jump), AnimatorConditionMode.IfNot, 0f, "Grounded");
        Cond(jump.AddTransition(idle), AnimatorConditionMode.If, 0f, "Grounded");

        AnimatorStateTransition anyDead = sm.AddAnyStateTransition(dead);
        Cond(anyDead, AnimatorConditionMode.If, 0f, "Dead");
        anyDead.canTransitionToSelf = false;
        Cond(dead.AddTransition(idle), AnimatorConditionMode.IfNot, 0f, "Dead");

        AnimatorControllerLayer weapons = new AnimatorControllerLayer();
        weapons.name = "Weapon";
        weapons.defaultWeight = 1f;
        weapons.stateMachine = new AnimatorStateMachine();
        weapons.stateMachine.name = "Weapon";
        c.AddLayer(weapons);
        AssetDatabase.AddObjectToAsset(weapons.stateMachine, c);

        AvatarMask mask = new AvatarMask();
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Body, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
        mask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
        AssetDatabase.AddObjectToAsset(mask, c);
        weapons.avatarMask = mask;

        AnimatorStateMachine wsm = weapons.stateMachine;
        AnimatorState knife = AddState(c, wsm, "Knife", Clip("Knife"));
        AnimatorState pistol = AddState(c, wsm, "Pistol", Clip("Pistol"));
        AnimatorState rifle = AddState(c, wsm, "Rifle", Clip("Rifle"));
        wsm.defaultState = pistol;
        AnimatorState[] ws = { knife, pistol, rifle };
        int[] ids = { 1, 2, 3 };
        for (int i = 0; i < ws.Length; i++)
        {
            AnimatorStateTransition t = wsm.AddAnyStateTransition(ws[i]);
            Cond(t, AnimatorConditionMode.Equals, ids[i], "Weapon");
            t.canTransitionToSelf = false;
        }

        EditorUtility.SetDirty(c);
        Debug.Log("ANIMFIX player layers=" + c.layers.Length + " states=" + sm.states.Length + "/" + wsm.states.Length);
    }

    static void FixMenu()
    {
        string path = "Assets/AnimatorController/MenuController.controller";
        AnimatorController c = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (c == null) { Debug.LogError("ANIMFIX menu controller missing"); return; }

        while (c.layers.Length > 0) c.RemoveLayer(0);
        AnimatorControllerLayer layer = new AnimatorControllerLayer();
        layer.name = "Base Layer";
        layer.defaultWeight = 1f;
        layer.stateMachine = new AnimatorStateMachine();
        layer.stateMachine.name = "Base Layer";
        c.AddLayer(layer);
        AssetDatabase.AddObjectToAsset(layer.stateMachine, c);

        AnimatorState idle = AddState(c, layer.stateMachine, "Idle", Clip("Idle"));
        layer.stateMachine.defaultState = idle;
        EditorUtility.SetDirty(c);
        Debug.Log("ANIMFIX menu layers=" + c.layers.Length + " states=" + layer.stateMachine.states.Length);
    }
}
