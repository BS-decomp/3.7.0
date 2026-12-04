using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static class AnimFixAvatar
{
    const string SkinPath = "Assets/Resources/player/PlayerSkin.prefab";
    const string AvatarPath = "Assets/Avatar/SimpleMilitary_CharactersAvatar.asset";

    static Transform Find(Transform t, string n)
    {
        if (t.name == n) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            Transform r = Find(t.GetChild(i), n);
            if (r != null) return r;
        }
        return null;
    }

    static HumanBone Hb(HumanBodyBones bone, string name)
    {
        return new HumanBone
        {
            humanName = HumanTrait.BoneName[(int)bone],
            boneName = name,
            limit = new HumanLimit { useDefaultValues = true }
        };
    }

    public static void Build()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(SkinPath);
        if (prefab == null) { Debug.LogError("FIXAVATAR missing prefab"); return; }
        GameObject go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.position = Vector3.zero;
        go.transform.rotation = Quaternion.identity;

        Transform armature = Find(go.transform, "Root_jnt");
        if (armature == null) { Debug.LogError("FIXAVATAR missing Root_jnt"); Object.DestroyImmediate(go); return; }

        HumanBone[] human =
        {
            Hb(HumanBodyBones.Hips, "Hips_jnt"),
            Hb(HumanBodyBones.Spine, "Body_jnt"),
            Hb(HumanBodyBones.Chest, "Spine_jnt"),
            Hb(HumanBodyBones.Head, "Head_jnt"),
            Hb(HumanBodyBones.LeftUpperArm, "UpperArm_Left_jnt"),
            Hb(HumanBodyBones.LeftLowerArm, "LowerArm_Left_jnt"),
            Hb(HumanBodyBones.LeftHand, "Hand_Left_jnt"),
            Hb(HumanBodyBones.RightUpperArm, "UpperArm_Right_jnt"),
            Hb(HumanBodyBones.RightLowerArm, "LowerArm_Right_jnt"),
            Hb(HumanBodyBones.RightHand, "Hand_Right_jnt"),
            Hb(HumanBodyBones.LeftUpperLeg, "UpperLeg_Left_jnt"),
            Hb(HumanBodyBones.LeftLowerLeg, "LowerLeg_Left_jnt"),
            Hb(HumanBodyBones.LeftFoot, "Foot_Left_jnt"),
            Hb(HumanBodyBones.RightUpperLeg, "UpperLeg_Right_jnt"),
            Hb(HumanBodyBones.RightLowerLeg, "LowerLeg_Right_jnt"),
            Hb(HumanBodyBones.RightFoot, "Foot_Right_jnt")
        };

        List<SkeletonBone> skeleton = new List<SkeletonBone>();
        AddSkeleton(armature, skeleton);

        HumanDescription hd = new HumanDescription
        {
            human = human,
            skeleton = skeleton.ToArray(),
            upperArmTwist = 0.5f,
            lowerArmTwist = 0.5f,
            upperLegTwist = 0.5f,
            lowerLegTwist = 0.5f,
            armStretch = 0.05f,
            legStretch = 0.05f,
            feetSpacing = 0f,
            hasTranslationDoF = false
        };

        Avatar built = AvatarBuilder.BuildHumanAvatar(go, hd);
        built.name = "SimpleMilitary_CharactersAvatar";
        Debug.Log("FIXAVATAR valid=" + built.isValid + " human=" + built.isHuman + " bones=" + skeleton.Count);
        if (!built.isValid || !built.isHuman)
        {
            Debug.LogError("FIXAVATAR build failed");
            Object.DestroyImmediate(go);
            return;
        }

        Avatar existing = AssetDatabase.LoadAssetAtPath<Avatar>(AvatarPath);
        if (existing == null) { Debug.LogError("FIXAVATAR existing avatar missing"); Object.DestroyImmediate(go); return; }
        EditorUtility.CopySerialized(built, existing);
        EditorUtility.SetDirty(existing);
        AssetDatabase.SaveAssets();
        AssetDatabase.ImportAsset(AvatarPath, ImportAssetOptions.ForceUpdate);
        Debug.Log("FIXAVATAR copied into " + AvatarPath + " human=" + existing.isHuman + " valid=" + existing.isValid);
        Object.DestroyImmediate(go);
    }

    static void AddSkeleton(Transform t, List<SkeletonBone> list)
    {
        list.Add(new SkeletonBone
        {
            name = t.name,
            position = t.localPosition,
            rotation = t.localRotation,
            scale = t.localScale
        });
        for (int i = 0; i < t.childCount; i++) AddSkeleton(t.GetChild(i), list);
    }
}
