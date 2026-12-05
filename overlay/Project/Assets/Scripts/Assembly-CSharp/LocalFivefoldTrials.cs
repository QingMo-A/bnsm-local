using System;
using System.Linq;

// One definition is shared by the activity UI, battle catalog and server.
internal static class LocalFivefoldTrials
{
    internal const int EventId = 900015;
    internal const int UnlockLevel = 20;
    internal const int FirstGold = 100000;
    internal const int FirstItem = (int)LocalCardRegistry.UniversalFragmentId;
    internal const int FirstItemCount = 3;
    internal const int WeeklyTokens = 10;
    internal const int CompletionTokens = 20;

    private const int Thief = LocalStoryChapter.QingMoCardFamily;
    private const int ExtremeJin = LocalStoryChapter.WeaponOwnerId;
    private const int SunPan = 70161;
    private const int LiuTian = 20191;
    private const int Hong = 30121;
    private const int Asura = 20201;

    internal sealed class Trial
    {
        internal readonly int Stage, HardStage, Family;
        internal readonly string Name, Hint, FinalHint, Style;
        internal readonly int[] FinalFamilies;

        internal Trial(int stage, int hardStage, int family, string name, string hint,
            string finalHint, string style, params int[] finalFamilies)
        {
            Stage = stage;
            HardStage = hardStage;
            Family = family;
            Name = name;
            Hint = hint;
            FinalHint = finalHint;
            Style = style;
            FinalFamilies = finalFamilies;
        }

        internal string Title => Stage == LocalStoryChapter.QingMoChallenge ? "QingMo 的五盗擂台" : Name + "擂台";
        internal int Id(bool hard) => hard ? HardStage : Stage;
    }

    internal static readonly Trial[] All = {
        new Trial(LocalStoryChapter.QingMoChallenge, 8704, Thief,
            "五盗", "五名狂躁痞子盗齐上阵，留意连续爆发。",
            "洪玄公和极魔能打出眩晕，痞子盗会追击。给关键位准备眩晕抗性。", "burst",
            Thief, Hong, Thief, ExtremeJin, Asura),
        new Trial(8701, 8705, ExtremeJin,
            "五极魔", "五位极魔千甄拳守擂，注意强化解除和闪避。",
            "极魔能解除强化并施加灼烧，修罗王可接灼烧连招。留好解异常和补血。", "control",
            ExtremeJin, LiuTian, ExtremeJin, Asura, SunPan),
        new Trial(8702, 8706, SunPan,
            "五孙蟠", "五位黑风炫舞孙蟠守擂。注意反伤和持续恢复。",
            "双孙蟠坐镇后排，配合前排牵制。带能打后排的卡，注意反伤再出手。", "sustain",
            LiuTian, ExtremeJin, Hong, SunPan, SunPan),
        new Trial(8703, 8707, LiuTian,
            "五柳天", "五位柳天守擂，注意格挡、吸血和强化解除。",
            "双柳天在前排靠格挡和吸血消耗，后排孙蟠续航。试试穿刺与后排压制。", "counter",
            LiuTian, LiuTian, Hong, Thief, SunPan)
    };

    internal static Trial Find(int stage) => All.FirstOrDefault(trial => trial.Stage == stage || trial.HardStage == stage);
    internal static int RewardStage(int stage) => Find(stage)?.Stage ?? stage;
    internal static string FirstClaim(int stage) => "fivefold/first/" + RewardStage(stage);

    internal static LocalStoryChapter[] Chapters() => All.SelectMany(trial => new[] {
        MakeChapter(trial, false), MakeChapter(trial, true)
    }).ToArray();

    private static LocalStoryChapter MakeChapter(Trial trial, bool hard)
    {
        var opening = new LocalStoryChapter.Encounter {
            Level = 99, Leader = hard ? 0 : 3, Cards = Enumerable.Repeat(trial.Family, 5).ToArray()
        };
        var final = new LocalStoryChapter.Encounter {
            Level = 99, Leader = trial.FinalFamilies[0] == trial.Family ? 1 : 4, Cards = trial.FinalFamilies
        };
        return new LocalStoryChapter {
            Id = trial.Id(hard), TemplateId = 49, Level = UnlockLevel, Line = "Character", BattleOnly = true, Boss = true,
            StoryId = "exhibition", StoryTitle = "五绝试炼", Title = trial.Title + (hard ? " · 绝境" : ""),
            MenuLabel = "五绝试炼", BattleArt = "OldForgeBattle", Opening = "五张名帖，四方擂台。",
            Scene = "五绝试炼的守擂者已经就位。",
            Goal = hard ? "连战两波。首波为五同名守擂，次波为终阵。" + trial.FinalHint
                : trial.Hint + " 五名敌人均为满养成。免费挑战，不计入比武排名。",
            Encounters = hard ? new[] { opening, final } : new[] { opening }
        };
    }
}
