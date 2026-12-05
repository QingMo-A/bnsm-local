#if BNSM_SERVER
extern alias game;
using game::BscTable;
#else
using BscTable;
using UnityEngine;
#endif
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Additive native skin catalogue. Never changes a character's unskinned artwork or stats.
public static class LocalCosmeticSkins
{
    public sealed class Definition
    {
        public readonly int Id, AncestorId, Price;
        public readonly string Asset, Name, Description;
        internal Definition(int id, int ancestor, string asset, string name, string description, int price)
        { Id = id; AncestorId = ancestor; Asset = asset; Name = name; Description = description; Price = price; }
        public string ResourceRoot => "LocalCosmeticSkins/" + Asset + "/";
        internal string PortraitPath => ResourceRoot + Asset;
        public string AtlasName => Asset + "Atlas";
        internal ItemData Item() => new ItemData { Id = Id, IdAlias = Asset, NameAlias = Name, DescAlias = Description, ItemType = ITEM_TYPE.ITEM_TYPE_CARD_SKIN };
        internal CardSkinData Skin(CardData ancestor)
        {
            if (ancestor == null || ancestor.EvolveFirstAncestor != AncestorId || string.IsNullOrEmpty(ancestor.Minimi))
                throw new InvalidDataException("Missing native cosmetic character family: " + AncestorId);
            return new CardSkinData { Id = Id, IdAlias = Asset, NameAlias = Name, DescAlias = Description,
                SkinItemId = Id, SkinItemIdAlias = Asset, AncestorCardId = AncestorId, AncestorCardIdAlias = ancestor.IdAlias,
                Sell = true, New = true, OriginalPrice = Price, SellPrice = Price, OpenVipLevel = 0,
                CardMini = Asset, CardMiniAtlas = AtlasName, CardSmall = Asset, CardBig = Asset,
                Minimi = ancestor.Minimi, Illustrator = "QingMo（AI辅助）" };
        }
#if !BNSM_SERVER
        internal bool Available => Resources.Load<Texture2D>(PortraitPath) != null && Resources.Load<GameObject>(ResourceRoot + "portrait-atlas") != null;
        internal Rect Frame { get; private set; } = new Rect(.17f, .43f, .65f, .55f);
        internal Rect Detail { get; private set; } = new Rect(.12f, .39f, .76f, .59f);
        internal Rect Selected { get; private set; } = new Rect(.09f, .35f, .86f, .64f);
        internal Rect Attack { get; private set; } = new Rect(.13f, .45f, .73f, .53f);
        internal Rect Shop { get; private set; } = new Rect(.02f, .02f, .96f, .96f);
        public Rect Avatar { get; private set; } = new Rect(400, 90, 320, 320);
        internal Definition WithArtworkLayout(Rect frame, Rect detail, Rect selected, Rect attack, Rect avatar, Rect? shop = null)
        { Frame = frame; Detail = detail; Selected = selected; Attack = attack; Avatar = avatar; Shop = shop ?? Shop; return this; }
        internal CardLayout Layout() => new CardLayout { CardName = Asset, CropOffset_X = Frame.x, CropOffset_Y = Frame.y,
            CropTilling_X = Frame.width, CropTilling_Y = Frame.height, ListOffset_X = Frame.x, ListOffset_Y = Frame.y,
            ListTilling_X = Frame.width, ListTilling_Y = Frame.height, NonCropPos_X = 0, NonCropPos_Y = 0 };
#endif
    }

    public static readonly IReadOnlyList<Definition> Entries = Array.AsReadOnly(new[] {
        new Definition(1900060002, 50301, "LocalPizidaoNightMaid", "夜宴女仆 痞子盗",
            "白面红鼻，笑迎夜宴。狂躁·痞子盗的女仆主题立绘皮肤；购买后可在卡牌的皮肤页穿上或换回原皮，不附加战斗属性。", 2400),
        new Definition(1900060003, 30161, "LocalExtremeJinEmberDragon", "玄烬龙君 千甄拳",
            "玄甲藏烬，赤龙垂冕。极魔·千甄拳的原创立绘皮肤：黑玉鳞甲、旧金龙首与赤绸长袍。购买后在卡牌皮肤页穿戴，可随时换回原皮；不附加战斗属性，小人模型沿用原版。", 2400)
#if !BNSM_SERVER
            .WithArtworkLayout(new Rect(.16f, .51f, .70f, .49f), new Rect(.07f, .43f, .84f, .57f),
                new Rect(.07f, .43f, .88f, .57f), new Rect(.10f, .43f, .82f, .57f), new Rect(400, 5, 280, 280))
#endif
        , new Definition(1900060004, 20201, "LocalAsuraTwinEdict", "两仪判 修罗王",
            "左执寒玉，右持朱锋。霸主·修罗王的原创立绘皮肤。购买后可在卡牌皮肤页穿戴与换回原皮。", 2400)
#if !BNSM_SERVER
            .WithArtworkLayout(new Rect(.19f, .48f, .62f, .52f), new Rect(.13f, .39f, .74f, .61f),
                new Rect(.09f, .38f, .82f, .62f), new Rect(.12f, .40f, .76f, .60f), new Rect(370, 45, 282, 282),
                new Rect(0f, 0f, 1f, 1f))
#endif
        , new Definition(1900060005, 50301, "LocalPizidaoScarletRevel", "绯幕狂欢 痞子盗",
            "铜铃一响，红幕开场。狂躁·痞子盗的绯幕舞台立绘皮肤。购买后可在卡牌皮肤页穿戴。", 2400)
#if !BNSM_SERVER
            .WithArtworkLayout(new Rect(.16f, .47f, .70f, .53f), new Rect(.08f, .39f, .84f, .61f),
                new Rect(.06f, .40f, .88f, .60f), new Rect(.10f, .44f, .80f, .56f), new Rect(374, 118, 300, 300),
                new Rect(0f, 0f, 1f, 1f))
#endif
    });
    internal static Definition Find(int id) => Entries.FirstOrDefault(entry => entry.Id == id);

#if !BNSM_SERVER
    internal static bool IsArtwork(string name) => Entries.Any(entry => name == entry.Asset);
    internal static UnityEngine.Object Load(string path, Type type)
    {
        string name = Path.GetFileName(path.Replace('\\', '/'));
        var entry = Entries.FirstOrDefault(item => name == item.Asset || name == item.AtlasName || name == item.AtlasName + "_Gray");
        if (entry == null || !entry.Available) return null;
        if (name == entry.Asset) return Resources.Load(entry.PortraitPath, type);
        if (name.EndsWith("_Gray", StringComparison.Ordinal)) return Resources.Load<Material>(entry.ResourceRoot + "portrait-gray");
        if (type == typeof(Material)) return Resources.Load<Material>(entry.ResourceRoot + "portrait-material");
        var prefab = Resources.Load<GameObject>(entry.ResourceRoot + "portrait-atlas");
        return type == typeof(UIAtlas) ? prefab.GetComponent<UIAtlas>() : (UnityEngine.Object)prefab;
    }
    internal static bool Apply(UITexture widget, CardData card, int skinId, Rect area, bool fullBody, bool selected, bool detail, bool attack)
    {
        var entry = Find(skinId);
        if (entry == null || card == null || card.EvolveFirstAncestor != entry.AncestorId || !entry.Available) return false;
        var texture = Resources.Load<Texture2D>(entry.PortraitPath);
        Rect crop = fullBody ? new Rect(0, 0, 1, 1) : selected ? entry.Selected : attack ? entry.Attack : detail ? entry.Detail : entry.Frame;
        widget.dynamicMainTextureName = entry.PortraitPath; widget.mainTexture = texture; widget.uvRect = crop;
        float aspect = texture.width * crop.width / (texture.height * crop.height);
        if (selected || fullBody || attack) { widget.FitPortrait(area, aspect, 0); widget.SetPortraitFade(selected); }
        else widget.CoverPortrait(area, crop, aspect, detail);
        return true;
    }
#endif
}
