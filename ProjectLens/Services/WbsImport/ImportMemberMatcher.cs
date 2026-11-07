using System.Text;

namespace ProjectLens.Services.WbsImport;

public static class ImportMemberMatcher
{
    private static readonly Dictionary<string, string> Kana = BuildKana();
    private static Dictionary<string, string> BuildKana()
    {
        var result = new Dictionary<string, string>();
        var rows = new[] {
            "ア:a イ:i ウ:u エ:e オ:o カ:ka キ:ki ク:ku ケ:ke コ:ko サ:sa シ:shi ス:su セ:se ソ:so",
            "タ:ta チ:chi ツ:tsu テ:te ト:to ナ:na ニ:ni ヌ:nu ネ:ne ノ:no ハ:ha ヒ:hi フ:fu ヘ:he ホ:ho",
            "マ:ma ミ:mi ム:mu メ:me モ:mo ヤ:ya ユ:yu ヨ:yo ラ:ra リ:ri ル:ru レ:re ロ:ro ワ:wa ヲ:o ン:n",
            "ガ:ga ギ:gi グ:gu ゲ:ge ゴ:go ザ:za ジ:ji ズ:zu ゼ:ze ゾ:zo ダ:da ヂ:ji ヅ:zu デ:de ド:do",
            "バ:ba ビ:bi ブ:bu ベ:be ボ:bo パ:pa ピ:pi プ:pu ペ:pe ポ:po ヴ:vu",
            "キャ:kya キュ:kyu キョ:kyo シャ:sha シュ:shu ショ:sho チャ:cha チュ:chu チョ:cho",
            "ニャ:nya ニュ:nyu ニョ:nyo ヒャ:hya ヒュ:hyu ヒョ:hyo ミャ:mya ミュ:myu ミョ:myo",
            "リャ:rya リュ:ryu リョ:ryo ギャ:gya ギュ:gyu ギョ:gyo ジャ:ja ジュ:ju ジョ:jo",
            "ビャ:bya ビュ:byu ビョ:byo ピャ:pya ピュ:pyu ピョ:pyo ティ:ti ディ:di トゥ:tu ドゥ:du",
            "ファ:fa フィ:fi フェ:fe フォ:fo ウィ:wi ウェ:we ウォ:wo シェ:she チェ:che ジェ:je ヴァ:va ヴィ:vi ヴェ:ve ヴォ:vo"
        };
        foreach (var pair in string.Join(' ', rows).Split(' ')) { var p = pair.Split(':'); result[p[0]] = p[1]; }
        return result;
    }

    public static string Romanize(string name)
    {
        var text = name.Normalize(NormalizationForm.FormKC);
        var output = new StringBuilder();
        var doubleNext = false;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == 'ッ') { doubleNext = true; continue; }
            if (text[i] == 'ー') { if (output.Length > 0 && "aeiou".Contains(output[^1])) output.Append(output[^1]); continue; }
            string syllable;
            if (i + 1 < text.Length && Kana.TryGetValue(text.Substring(i, 2), out var digraph)) { syllable = digraph; i++; }
            else syllable = Kana.GetValueOrDefault(text[i].ToString(), text[i].ToString());
            if (doubleNext && syllable.Length > 0 && !"aeiou".Contains(syllable[0])) output.Append(syllable[0]);
            output.Append(syllable); doubleNext = false;
        }
        return output.ToString();
    }

    private static string Normalize(string value) => string.Concat(Romanize(value).ToLowerInvariant().Where(char.IsLetterOrDigit));
    public static int? Suggest(string name, IReadOnlyList<ImportChoice> members)
    {
        var source = Normalize(name);
        if (source.Length == 0) return null;
        var ranked = members.Select(x => (x.Id, Score: Distance(source, Normalize(x.Name)) / (double)Math.Max(source.Length, Normalize(x.Name).Length)))
            .OrderBy(x => x.Score).ToList();
        return ranked.Count > 0 && ranked[0].Score <= .45 && (ranked.Count == 1 || ranked[1].Score - ranked[0].Score > .05)
            ? ranked[0].Id : null;
    }

    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var next = new int[b.Length + 1]; next[0] = i;
            for (var j = 1; j <= b.Length; j++) next[j] = Math.Min(Math.Min(next[j - 1] + 1, previous[j] + 1), previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            previous = next;
        }
        return previous[b.Length];
    }
}
