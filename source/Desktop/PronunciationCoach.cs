using static ReadAloudStudio.UiText;

namespace ReadAloudStudio;

internal sealed record TranscriptFact(string Kind, int Index, string Reference, string Heard,
    string Target, string Alternative, string Position = "", int Count = 1);
internal sealed record CoachAdvice(string Feature, string Target, string Contrast, string? Practice);
internal sealed record CoachFinding(string Kind, int Index, string Reference, string Heard="", string Target="",
    string Alternative="", string Position="")
{
    public string PracticeCue
    {
        get
        {
            if (Kind=="ending") return Tr("CoachEndingCue",Reference,Target);
            var cue=MainWindow.ArticulationCue(Target);
            if (cue==Tr("CueGeneral"))
            {
                var sounds=SoundContrast.For(this,LanguageCode);
                if (sounds.Differences.FirstOrDefault() is { } dimension)
                    return Tr("CoachPracticeFeature",Reference,Target,sounds.Target[dimension]);
            }
            return Tr("CoachTargetCue",Target,Reference,cue);
        }
    }
    public string Description
    {
        get
        {
            string where = Position switch {
                "initial" => Tr("SoundAtStart"), "middle" => Tr("SoundInMiddle"), "final" => Tr("SoundAtEnd"), _ => Tr("SoundInWord")
            };
            return Kind switch {
                "corroborated" => Tr("ObservationBoth",Reference,Heard,where,Target,Alternative),
                "acoustic" when string.Equals(Heard,Reference,StringComparison.OrdinalIgnoreCase) =>
                    Tr("ObservationSame",Reference,where,Target,Alternative),
                "acoustic" => Tr("ObservationPhone",Reference,where,Target,Alternative),
                "contrast" => Tr("ObservationDictionary",Reference,Heard,where,Target,Alternative),
                "ending" => Tr("ObservationEnding",Reference,Heard,Target),
                "homophone" => Tr("EvidenceHomophone",Reference,Heard),
                "delete" => Tr("ObservationMissing",Reference),
                "insert" => Tr("ObservationExtra",Heard),
                "flag" => Tr("ObservationFlag",Reference),
                _ => Tr("ObservationWordsOnly",Reference,Heard)
            };
        }
    }

    private static string PhonePosition(Word word,Phone phone)
    {
        int i = word.Phones.IndexOf(phone);
        if (i < 0 || word.Phones.Count == 1) return "whole";
        return i == 0 ? "initial" : i == word.Phones.Count-1 ? "final" : "middle";
    }

    public static List<CoachFinding> Collect(IReadOnlyList<TranscriptFact> facts, IReadOnlyList<Word> words,
        int first, int count, bool acoustic)
    {
        var result = new List<CoachFinding>();
        foreach (var fact in facts)
        {
            if (fact.Kind=="replace" && string.Equals(fact.Reference,fact.Heard,StringComparison.OrdinalIgnoreCase)) continue;
            int index = first + fact.Index;
            var word = words.ElementAtOrDefault(index);
            var phone = acoustic && word?.CanPlay == true ? word.Candidate : null;
            bool agree = fact.Kind == "contrast" && phone != null &&
                phone.Expected == fact.Target && phone.Heard == fact.Alternative;
            result.Add(new(agree ? "corroborated" : fact.Kind, fact.Kind == "insert" ? -1 : index,
                fact.Reference,fact.Heard,fact.Target,fact.Alternative,agree ? PhonePosition(word!,phone!) : fact.Position));
        }
        if (acoustic)
        {
            foreach (var word in words.Skip(first).Take(count).Where(w => w.CanPlay && w.NeedsReview).OrderByDescending(w => w.ReviewPriority))
            {
                if (result.Any(f => f.Index == word.Index && f.Kind == "corroborated")) continue;
                if (word.Candidate is { } phone)
                {
                    int local = word.Index-first;
                    var change = facts.FirstOrDefault(f => f.Kind!="insert" && f.Index<=local && local<f.Index+f.Count);
                    string heard = change==null ? word.Text : change.Count==1 ? change.Heard : "";
                    result.Add(new("acoustic",word.Index,word.Text,heard,phone.Expected,phone.Heard,PhonePosition(word,phone)));
                }
                else if (word.Flagged && !result.Any(f => f.Index == word.Index))
                    result.Add(new("flag",word.Index,word.Text));
            }
        }
        return result.OrderBy(f => f.Kind switch {
            "corroborated" => 0, "acoustic" => 1, "contrast" or "ending" => 2, "homophone" => 4, _ => 3
        }).Take(12).ToList();
    }
}
