using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

// Decides whether a new password is good enough. It works offline, so nothing about the password leaves the computer.
static class Passwords
{
    // ===================== VARIABLES =====================
    public const int Shortest = 15;
    const int Parts = 8;      // how many unpredictable parts a password needs
    // =====================================================

    // A few hundred of the words that lead every published list of leaked passwords, and words people would pick for this app.
    // With 15 characters or more, common passwords are nearly always these words joined up with dates and keyboard runs.
    static readonly HashSet<string> Common = new HashSet<string>((
        "password passwort passwd passcode passphrase pass word login logon letmein welcome welkom bienvenue admin administrator root user guest default master changeme change secret private access enter open unlock " +
        "test testing temp temporary example sample demo iloveyou loveyou lovely love lover forever baby babygirl babyboy princess prince queen king angel angels sweetie sweetheart honey darling beautiful gorgeous sexy cutie " +
        "monkey dragon tiger lion panther eagle falcon hawk wolf bear puppy kitty kitten horse dolphin butterfly turtle chicken cowboy ranger hunter killer shadow ghost phantom ninja warrior soldier marine captain " +
        "superman batman spiderman ironman pokemon pikachu naruto starwars skywalker matrix gandalf hogwarts harrypotter minecraft fortnite roblox playstation nintendo xbox samsung google facebook instagram youtube twitter whatsapp microsoft windows apple iphone android computer laptop internet server network system database oracle cisco " +
        "football baseball basketball soccer hockey softball volleyball tennis golf cricket rugby liverpool chelsea arsenal barcelona juventus yankees lakers cowboys steelers eagles redsox packers broncos " +
        "sunshine rainbow flower flowers rose sunflower summer winter spring autumn fall january february march april may june july august september october november december monday tuesday wednesday thursday friday saturday sunday " +
        "michael jennifer jessica jordan ashley daniel thomas robert matthew andrew joshua anthony charlie william nicole michelle amanda melissa hannah samantha george maggie buster ginger pepper cookie cheese chocolate banana orange cherry coffee peanut pumpkin butter sugar candy " +
        "money dollar lucky freedom liberty america canada england london paris newyork texas california florida chicago boston dallas houston mexico australia india family friends mother father daddy mommy brother sister jesus christ jesuschrist church heaven blessed faith grace hello goodbye thanks please whatever nothing trustno mustang corvette ferrari porsche mercedes harley yamaha honda toyota " +
        "silver golden diamond crystal purple yellow green black white blue pink red music guitar rocker rockstar metallica nirvana eminem startrek merlin wizard magic soccer gamer player hacker success winner number hospital clinic doctor doctors nurse medical medicine health radiology radiologist xray dicom vault dicomvault patient patients office company business work school college university student teacher security secure safe safety backup " +
        "abc xyz qwe asd zxc qaz wsx edc qwerty qwertz azerty asdf zxcvbn").Split(' '));

    // Whole phrases that are famous enough to be guessed, however long they are
    static readonly string[] Phrases = { "correcthorsebatterystaple", "tobeornottobe", "maytheforcebewithyou", "thequickbrownfox", "jumpsoverthelazydog", "openthepodbaydoors", "itwasthebestoftimes", "inthebeginning", "ourfatherwhoartinheaven", "wethepeople", "onceuponatime", "loremipsum", "dolorsitamet", "twinkletwinklelittlestar", "happybirthdaytoyou", "winteriscoming", "ihaveadream", "youshallnotpass", "livelaughlove", "neverforget", "ilovemyfamily", "thisismypassword", "nevergonnagiveyouup", "iamyourfather" };

    // Neighbours on the keyboard and in the alphabet
    static readonly string[] Runs = new[] { "abcdefghijklmnopqrstuvwxyz", "01234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm", "qwertzuiop", "azertyuiop", "1qaz2wsx3edc4rfv5tgb6yhn7ujm8ik9ol0p", "!@#$%^&*()" }.SelectMany(r => new[] { r, new string(r.Reverse().ToArray()) }).ToArray();

    // Empty when the password is acceptable, otherwise the reason it is not
    public static string Problem(string password, string name)
    {
        string text = password.Normalize(NormalizationForm.FormKC);
        if (text.Length < Shortest) return "Use at least " + Shortest + " characters. Four or five random words work well.";
        if (text.Distinct().Count() < 6) return "That password repeats itself too much.";
        string low = new string(text.ToLowerInvariant().Where(c => !char.IsWhiteSpace(c)).ToArray()), plain = new string(low.Where(char.IsLetterOrDigit).ToArray());
        int parts = Count(low, name); int signs = low.Length - plain.Length; if (signs <= 4) parts = Math.Min(parts, Count(plain, name) + signs / 2);
        return parts < Parts ? "That password is too easy to guess: it is mostly common words, names, dates or keyboard patterns. Four or five random words work well." : "";
    }

    static string Letters(string s, char one) { return s.Replace('0', 'o').Replace('1', one).Replace('3', 'e').Replace('4', 'a').Replace('5', 's').Replace('7', 't').Replace('@', 'a').Replace('$', 's').Replace('!', one); }

    // A common word, a run, a date or a repeat counts as one part. So does any other character.
    static int Count(string s, string name)
    {
        var names = KeyFile.Clean(name).ToLowerInvariant().Split(' ', '-', '.', '\'').Where(n => n.Length > 2).ToList(); var forms = new[] { s, Letters(s, 'i'), Letters(s, 'l') }; int parts = 0;
        for (int at = 0; at < s.Length; parts++)
        {
            int most = 1;
            foreach (var form in forms)
            {
                for (int n = Math.Min(20, s.Length - at); n > most; n--) if (Common.Contains(form.Substring(at, n))) most = n;
                foreach (var p in Phrases.Concat(names)) if (p.Length > most && string.CompareOrdinal(form, at, p, 0, p.Length) == 0) most = p.Length;
            }
            foreach (var run in Runs) { int from = run.IndexOf(s[at]), n = 0; while (from >= 0 && at + n < s.Length && from + n < run.Length && s[at + n] == run[from + n]) n++; if (n > 2) most = Math.Max(most, n); }
            int same = 1; while (at + same < s.Length && s[at + same] == s[at]) same++; most = Math.Max(most, same);
            if (at + 4 <= s.Length && (s.Substring(at, 2) == "19" || s.Substring(at, 2) == "20") && char.IsDigit(s[at + 2]) && char.IsDigit(s[at + 3])) most = Math.Max(most, 4);
            for (int n = Math.Min(at, s.Length - at); n > Math.Max(most, 2); n--) if (s.Substring(0, at).Contains(s.Substring(at, n))) { most = n; break; }
            at += most;
        }
        return parts;
    }
}
