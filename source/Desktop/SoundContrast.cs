using System.Text.RegularExpressions;

namespace ReadAloudStudio;

// Broad British citation forms. These features describe sounds, not measured tongue positions.
internal sealed record SoundContrast(Dictionary<string,string> Target, Dictionary<string,string> Other)
{
    private static readonly (string Dimension,string Label,string Phones)[] Inventory = [
        ("place","Lips","p b m"), ("place","LipTeeth","f v"), ("place","Dental","θ ð"),
        ("place","Ridge","t d n l s z"), ("place","PostRidge","ʃ ʒ tʃ dʒ ɹ r"),
        ("place","Palate","j"), ("place","Velum","k ɡ g ŋ"), ("place","Glottis","h"), ("place","LipsVelum","w"),
        ("airflow","Closure","p b t d k ɡ g"), ("airflow","Friction","f v θ ð s z ʃ ʒ h"),
        ("airflow","Affricate","tʃ dʒ"), ("airflow","Nasal","m n ŋ"), ("airflow","Lateral","l"),
        ("airflow","Approx","ɹ r w j"), ("voice","Voiceless","p f θ t s ʃ tʃ k h"),
        ("voice","Voiced","b m v ð d z n l ʒ dʒ ɹ r j w ɡ g ŋ"),
        ("height","Close","i iː u uː"), ("height","NearClose","ɪ ʊ"), ("height","Mid","ə ɜː"),
        ("height","CloseMid","e oː"), ("height","OpenMid","ɛ ʌ ɔː"), ("height","NearOpen","æ"),
        ("height","Open","a ɑː ɒ"), ("tongue","Front","i iː e ɛ æ a"), ("tongue","NearFront","ɪ"),
        ("tongue","Central","ə ɜː"), ("tongue","NearBack","ʊ"), ("tongue","Back","u uː oː ʌ ɔː ɑː ɒ"),
        ("lips","Round","u uː ʊ ɔː oː ɒ"), ("lips","Unround","i iː ɪ e ɛ æ ə ɜː ʌ ɑː a"),
        ("glide","ToKitFront","eɪ"), ("glide","ToKitOpen","aɪ"), ("glide","ToKitRound","ɔɪ"),
        ("glide","ToFootMid","əʊ oʊ"), ("glide","ToFootOpen","aʊ"), ("glide","FromKit","ɪə iə"),
        ("glide","FromSquare","eə ɛə"), ("glide","FromFoot","ʊə")
    ];

    private static readonly Regex SlashPhone = new(@"/([^/\s]{1,16})/",RegexOptions.Compiled);
    private static readonly Regex Overclaim = new(@"你(?:把|读成了|发成了|漏掉了)|一定|肯定|证明你|you (?:pronounced|said|omitted|dropped)|definitely|certainly",RegexOptions.IgnoreCase);
    private static readonly Regex Cjk = new(@"[\u3400-\u9fff]");
    private static readonly Regex Larynx = new(@"声带|vocal (?:cord|fold)s?",RegexOptions.IgnoreCase);
    private static readonly Regex Voicing = new(@"声带(?:也|会|同时|轻微)?[振震]动|(?:the |your )?vocal (?:fold|cord)s (?:also )?vibrat(?:e|ing)\b",RegexOptions.IgnoreCase);
    private static readonly Regex NoVoicing = new(@"声带(?:并不|没有|不)[振震]动|(?:the |your )?vocal (?:fold|cord)s (?:do not|don't) vibrate\b|without vocal (?:fold|cord) vibration",RegexOptions.IgnoreCase);

    private static Dictionary<string,string> Features(string phone,string language)
    {
        var values = new Dictionary<string,string>();
        foreach (var (dimension,label,phones) in Inventory)
            if (phones.Split(' ').Contains(phone)) values[dimension] = UiText.For(language,"Trait"+label);
        return values;
    }

    public static SoundContrast For(CoachFinding finding,string language)
    {
        if (finding.Kind == "ending")
            return new(new(){{"ending",UiText.For(language,"TraitEndingPresent")}},new(){{"ending",UiText.For(language,"TraitEndingAbsent")}});
        return new(Features(finding.Target,language),Features(finding.Alternative,language));
    }

    public IEnumerable<string> Differences => Target.Keys.Where(key => Other.TryGetValue(key,out var value) && value != Target[key]);
    public bool CanExplain => Differences.Any();

    private static bool ContainsTerm(string line,string term) =>
        term.Length > 0 && line.Contains(term,StringComparison.OrdinalIgnoreCase);

    private static bool WrongTerm(string line,string expected,string other) =>
        ContainsTerm(ContainsTerm(expected,other) ? line.Replace(expected,"",StringComparison.OrdinalIgnoreCase) : line,other);

    private static bool NamesOtherWord(string line,string word,string other)
    {
        if (other.Length==0 || other.Equals(word,StringComparison.OrdinalIgnoreCase)) return false;
        string pattern=@"(?<![A-Za-z0-9'])"+Regex.Escape(other)+@"(?![A-Za-z0-9'])";
        return Regex.IsMatch(line,pattern,RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    }

    private bool Contradicts(string line,Dictionary<string,string> expected,Dictionary<string,string> other) =>
        Differences.Any(k=>WrongTerm(line,expected[k],other[k]));

    private static bool SupportedVoicing(string line,IReadOnlyDictionary<string,string> features,string language)
    {
        if (!Larynx.IsMatch(line)) return true;
        if (!features.TryGetValue("voice",out string? voice)) return false;
        // The folds can vibrate. A closure or narrowing at the gum ridge is made by the tongue.
        var permitted=voice==UiText.For(language,"TraitVoiced") ? Voicing : NoVoicing;
        return !Larynx.IsMatch(permitted.Replace(line,""));
    }

    private static bool ValidLine(string line,string language,string allowedPhone)
    {
        if (line.Any(char.IsControl) || Overclaim.IsMatch(line) || (language==UiText.Chinese) != Cjk.IsMatch(line)) return false;
        if (SlashPhone.Matches(line).Any(m => m.Groups[1].Value != allowedPhone)) return false;
        string prose=SlashPhone.Replace(line,"");
        int divider=prose.IndexOf(" · ",StringComparison.Ordinal);
        if (divider>=0) prose=prose[(divider+3)..];
        return !Regex.IsMatch(prose,@"[\u0250-\u02afθðʃʒŋæɑː]") &&
            !Regex.IsMatch(prose,@"音节|syllable|拼写|spell(?:ing)?|替换为|汉语没有|your accent",RegexOptions.IgnoreCase) &&
            (language==UiText.Chinese ? Cjk.Matches(prose).Count>=6 : Regex.Matches(prose,@"[a-zA-Z]+").Count>=4);
    }

    public bool Supports(string feature,string target,string contrast,CoachFinding finding,string language)
    {
        if (!Differences.Contains(feature) || !ValidLine(target,language,finding.Target) ||
            !ValidLine(contrast,language,finding.Alternative)) return false;
        return ContainsTerm(target,Target[feature]) && ContainsTerm(contrast,Other[feature]) &&
            !NamesOtherWord(target,finding.Reference,finding.Heard) && !NamesOtherWord(contrast,finding.Heard,finding.Reference) &&
            SupportedVoicing(target,Target,language) && SupportedVoicing(contrast,Other,language) &&
            !Contradicts(target,Target,Other) && !Contradicts(contrast,Other,Target);
    }

    public bool SupportsPractice(string line,string feature,CoachFinding finding,string language)
    {
        if (!ValidLine(line,language,finding.Target) || NamesOtherWord(line,finding.Reference,finding.Heard) ||
            !SupportedVoicing(line,Target,language) || Contradicts(line,Target,Other)) return false;
        if (ContainsTerm(line,Target[feature])) return true;
        return Target[feature] switch {
            "齿间" => line.Contains("齿之间") || line.Contains("牙齿中间"),
            "先闭塞再摩擦" => line.Contains("挡住气流") && line.Contains("摩擦"),
            "保留词尾" => line.Contains("词尾") && line.Contains("/"+finding.Target+"/"),
            _ => false
        };
    }
}
