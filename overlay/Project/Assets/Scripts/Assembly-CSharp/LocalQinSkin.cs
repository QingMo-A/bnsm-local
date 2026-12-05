#if BNSM_SERVER
extern alias game;
using game::BscTable;
#else
using BscTable;
using UnityEngine;
#endif
using System;

public static class LocalQinSkin
{
    public const int Id = 1900060001;
    public const int AncestorId = 20101;
    public const int ReferenceSkinId = 1000;
    public const string AssetName = "LocalQinCangyan";
    public const string AtlasName = AssetName + "Atlas";
    public const string Name = "苍焰 秦义绝";
    private const string Description = "青焰覆刃，墨羽披霜。秦义绝的外观皮肤。";

    internal static CardSkinData CreateSkin(CardSkinData reference, CardData ancestor)
    {
        if (reference == null || reference.AncestorCardId != AncestorId || ancestor == null ||
            ancestor.EvolveFirstAncestor != AncestorId || string.IsNullOrEmpty(ancestor.Minimi))
            throw new InvalidOperationException("Missing Qin Yijue skin reference or card family.");
        return new CardSkinData
        {
            Id = Id, IdAlias = AssetName, NameAlias = Name, DescAlias = Description,
            SkinItemId = Id, SkinItemIdAlias = AssetName,
            AncestorCardId = AncestorId, AncestorCardIdAlias = ancestor.IdAlias,
            OriginalPrice = reference.OriginalPrice, SellPrice = reference.SellPrice,
            Sell = true, New = true, OpenVipLevel = reference.OpenVipLevel,
            CardMini = AssetName, CardMiniAtlas = AtlasName, CardSmall = AssetName, CardBig = AssetName,
            Minimi = ancestor.Minimi, Illustrator = "NCSOFT"
        };
    }

    internal static ItemData CreateItem() => new ItemData
    {
        Id = Id, IdAlias = AssetName, NameAlias = Name, DescAlias = Description,
        ItemType = ITEM_TYPE.ITEM_TYPE_CARD_SKIN
    };

#if !BNSM_SERVER
    public const string ResourceRoot = "LocalQinSkin/";
    public const string PortraitPath = ResourceRoot + AssetName;
    public const string CutoutName = AssetName + "Cutout";
    internal const string CutoutPath = ResourceRoot + CutoutName;
    internal static readonly Rect CardCrop = new Rect(.10f, .193f, .651f, .643f);
    internal static readonly Rect DetailCrop = new Rect(.065f, .107f, .754f, .728f);
    internal static readonly Rect SelectedCrop = new Rect(.055f, .20f, .87f, .79f);
    internal static readonly Rect ShopCrop = new Rect(.055f, .16f, .865f, .825f);
    internal static readonly Rect AttackCrop = new Rect(.177f, .398f, .651f, .42f);

    private static bool? available;
    internal static bool Available => available ??= Resources.Load<Texture2D>(PortraitPath) != null &&
        Resources.Load<Texture2D>(CutoutPath) != null &&
        Resources.Load<GameObject>(ResourceRoot + "portrait-atlas") != null;

    internal static CardLayout CreateLayout() => new CardLayout
    {
        CardName = AssetName,
        CropOffset_X = CardCrop.x, CropOffset_Y = CardCrop.y,
        CropTilling_X = CardCrop.width, CropTilling_Y = CardCrop.height,
        ListOffset_X = CardCrop.x, ListOffset_Y = CardCrop.y,
        ListTilling_X = CardCrop.width, ListTilling_Y = CardCrop.height,
        NonCropPos_X = 0f, NonCropPos_Y = 0f
    };

    internal static UnityEngine.Object LoadAsset(string path, Type type)
    {
        string key = System.IO.Path.GetFileName(path);
        if (string.Equals(key, AssetName, StringComparison.OrdinalIgnoreCase))
            return Resources.Load(path.IndexOf("/crop/", StringComparison.OrdinalIgnoreCase) >= 0 ? CutoutPath : PortraitPath, type);
        if (string.Equals(key, AtlasName + "_Gray", StringComparison.OrdinalIgnoreCase))
            return Resources.Load<Material>(ResourceRoot + "portrait-gray");
        if (!string.Equals(key, AtlasName, StringComparison.OrdinalIgnoreCase)) return null;
        if (type == typeof(Material)) return Resources.Load<Material>(ResourceRoot + "portrait-material");
        var prefab = Resources.Load<GameObject>(ResourceRoot + "portrait-atlas");
        return prefab != null && type == typeof(UIAtlas) ? prefab.GetComponent<UIAtlas>() : (UnityEngine.Object)prefab;
    }
#endif
}
