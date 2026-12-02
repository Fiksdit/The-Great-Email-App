// FILE: src/GreatEmailApp.Core/Spam/SpamFilter.cs
// Created: 2026-05-15 | Revised: 2026-12-02 | Rev: 3
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// Keyword + heuristic spam classifier. Scoring is intentionally simple — we
// want easy-to-explain "why was this junked?" reasons in the verdict.
// All rules add to a 0-100 score, clamped at the ends. TrustedSenders short-
// circuits with Clean; BlockedSenders short-circuits with score=100.
//
// Order of evaluation:
//   1. Allowlist check  -> immediate Clean
//   2. Blocklist check  -> immediate Spam (score 100, single reason)
//   3. Keyword sweep (subject hits worth more than preview hits)
//   4. Heuristic sweep (all-caps subject, excessive punctuation, throwaway
//      sender display name, mostly-digit local part)
//   5. Compare final score to ThresholdScore -> Spam / Suspicious / Clean
//
// What we deliberately DON'T look at in Phase 1:
//   - Full body (BodyHtml/BodyPlain are populated lazily via FetchBodyAsync;
//     not available at poll time, only Preview is)
//   - X-Spam-Score / X-Spam-Flag headers (Message.cs doesn't expose them;
//     adding that is a downstream ImapService change for a future phase)

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Spam;

public sealed class SpamFilter : ISpamFilter
{
    // Per-rule weights. Tuned so two strong subject keyword hits OR one keyword
    // hit plus a caps-shouting subject crosses the default 70 threshold.
    private const int KeywordSubjectHit       = 40;
    private const int KeywordPreviewHit       = 25;
    private const int AllCapsSubjectBonus     = 30;
    private const int ExcessivePunctuationBonus = 25;
    private const int EmptyDisplayNameBonus   = 5;
    private const int NumericLocalPartBonus   = 20;
    private const int LookAlikeDecisive       = 70;  // ≥2 look-alike words → Spam at default threshold
    private const int LookAlikeSingle         = 40;
    private const int BrandImpersonation      = 80;  // decisive at the default threshold

    public SpamVerdict Classify(Message message, SpamFilterConfig config)
    {
        if (message is null) return new SpamVerdict(SpamKind.Clean, 0, Array.Empty<string>());

        // 1. Allowlist — short-circuit. Trusted senders are never spam, even
        // if their email contains "viagra" verbatim. Protects against false
        // positives from real correspondents discussing pharmacy, payments,
        // verification, etc.
        if (IsSenderInList(message.SenderEmail, config.TrustedSenders))
            return new SpamVerdict(SpamKind.Clean, 0, new[] { "Sender is in trusted list" });

        var reasons = new List<string>();

        // 2. Blocklist — opposite short-circuit.
        if (IsSenderInList(message.SenderEmail, config.BlockedSenders))
        {
            reasons.Add("Sender is in blocked list");
            return new SpamVerdict(SpamKind.Spam, 100, reasons);
        }

        int score = 0;
        var subject = (message.Subject ?? "").Trim();
        var preview = (message.Preview ?? "").Trim();
        var senderEmail = (message.SenderEmail ?? "").Trim();
        var senderName = (message.Sender ?? "").Trim();

        // 3. Keyword sweep — case-insensitive substring match against subject
        // and preview. Subject hits weighted higher because spammers can't
        // hide their pitch from the subject line, but can pad the preview.
        foreach (var kw in config.SubjectKeywords)
        {
            if (string.IsNullOrWhiteSpace(kw)) continue;
            if (subject.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += KeywordSubjectHit;
                reasons.Add($"Subject contains \"{kw}\"");
            }
            else if (preview.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += KeywordPreviewHit;
                reasons.Add($"Preview contains \"{kw}\"");
            }
        }

        // 4. Heuristics.

        // 4a. Subject shouting. Counts only letters so "RE: " prefixes and
        // digits don't disqualify a normal reply. >5 letters required so
        // legitimate abbreviations ("FW", "OT", "FYI") don't trigger.
        if (IsShouting(subject))
        {
            score += AllCapsSubjectBonus;
            reasons.Add("Subject is ALL CAPS");
        }

        // 4b. Excessive punctuation (!!!, ???, $$$, !!!!!). Triggers on 3+
        // consecutive of the same special char.
        if (HasExcessivePunctuation(subject))
        {
            score += ExcessivePunctuationBonus;
            reasons.Add("Subject has excessive punctuation");
        }

        // 4c. Empty display name — many newsletters and real senders also
        // omit it, so this is only a small bonus.
        if (string.IsNullOrWhiteSpace(senderName)
            || string.Equals(senderName, senderEmail, StringComparison.OrdinalIgnoreCase))
        {
            score += EmptyDisplayNameBonus;
            reasons.Add("Sender has no display name");
        }

        // 4d. Mostly-numeric local-part — "john8472923@whatever.tld" is far
        // more often a throwaway spam account than a real correspondent.
        if (HasMostlyNumericLocalPart(senderEmail))
        {
            score += NumericLocalPartBonus;
            reasons.Add("Sender local-part is mostly digits");
        }

        // 4e. Look-alike letters — capital I posing as lowercase l (and vice
        // versa) to dodge word filters: "BIack Friday", "KEURlG", "tooIs".
        // On the owner's mail: 77 of 898 spam, 0 of 3,701 good messages.
        // Two such words is decisive; one is a strong nudge.
        var lookAlikes = CountLookAlikeWords(message);
        if (lookAlikes >= 2)
        {
            score += LookAlikeDecisive;
            reasons.Add($"{lookAlikes} words use look-alike letters (I for l)");
        }
        else if (lookAlikes == 1)
        {
            score += LookAlikeSingle;
            reasons.Add("A word uses look-alike letters (I for l)");
        }

        // 4f. Brand impersonation — the display name claims a well-known
        // brand ("DocuSign", "SSA Document Services", "U.S. Postal") but the
        // address isn't one of that brand's domains. The owner's most common
        // phishing (FIX-2026-12-02-002); in the mail cache every real brand
        // sender used its own domain. Decisive on its own.
        if (ImpersonatedBrand(message) is { } brand)
        {
            score += BrandImpersonation;
            reasons.Add($"Sender name claims {brand}, but the address is at {SenderDomain(senderEmail)}");
        }

        // 5. Clamp + decide.
        if (score < 0) score = 0;
        if (score > 100) score = 100;

        var kind = score >= config.ThresholdScore ? SpamKind.Spam
                 : score > 0 ? SpamKind.Suspicious
                 : SpamKind.Clean;

        return new SpamVerdict(kind, score, reasons);
    }

    // --------------------------------------------------------------------- //
    // Helpers
    // --------------------------------------------------------------------- //

    /// <summary>Public trust check for the engine's learning layer (same rules as Classify).</summary>
    public static bool IsTrustedSender(string? email, SpamFilterConfig config) =>
        IsSenderInList(email, config.TrustedSenders);

    // Brands phishers pose as, matched as whole words in the display name,
    // with the domains the real company mails from (an address at the domain
    // or any subdomain of it passes). Bare surnames / first names that are
    // also brands (Norton, Chase, Apple) are left out or need a second word.
    private static readonly (string Name, System.Text.RegularExpressions.Regex Pattern, string[] Domains)[] Brands =
    {
        Brand("DocuSign", @"docu\s?sign", "docusign.com", "docusign.net"),
        Brand("Social Security (SSA)", @"ssa|social security", "ssa.gov"),
        Brand("the U.S. Postal Service", @"usps|u\.?\s?s\.?\s?postal|postal service", "usps.com", "usps.gov"),
        Brand("the IRS", @"irs|internal revenue", "irs.gov"),
        Brand("Microsoft", @"microsoft|office\s?365|microsoft\s?365|onedrive|sharepoint",
            "microsoft.com", "office.com", "office365.com", "microsoftonline.com", "onedrive.com",
            "sharepoint.com", "outlook.com", "live.com", "xbox.com", "microsoft"), // "microsoft" = the .microsoft TLD (teams.mail.microsoft)
        // Co-branded cards mail from the issuing bank: Amazon Store Card (Synchrony),
        // Amazon Business card (US Bank), Prime Visa (Chase), PayPal Credit (Synchrony).
        Brand("Amazon", @"amazon", "amazon.com", "amazon.ca", "amazon.co.uk", "amazonses.com", "amazonaws.com",
            "synchronybank.com", "synchrony.com", "usbank.com", "chase.com", "americanexpress.com"),
        Brand("PayPal", @"paypal", "paypal.com", "synchronybank.com", "synchrony.com"),
        Brand("Apple", @"apple\s?(id|support|pay|store)|icloud|itunes|app\s?store", "apple.com", "icloud.com"),
        Brand("Netflix", @"netflix", "netflix.com"),
        Brand("Google", @"google", "google.com", "youtube.com"),
        Brand("Intuit / QuickBooks", @"intuit|quickbooks", "intuit.com", "quickbooks.com"),
        Brand("McAfee", @"mcafee", "mcafee.com"),
        Brand("Norton", @"norton\s?(360|antivirus|security)|nortonlifelock|lifelock", "norton.com", "nortonlifelock.com", "gen.digital"),
        Brand("Geek Squad", @"geek\s?squad", "geeksquad.com", "bestbuy.com"),
        Brand("FedEx", @"fedex", "fedex.com"),
        Brand("DHL", @"dhl", "dhl.com", "dhl.de"),
        Brand("Wells Fargo", @"wells\s?fargo", "wellsfargo.com"),
        Brand("Bank of America", @"bank\s?of\s?america", "bankofamerica.com", "bofa.com"),
        Brand("Coinbase", @"coinbase", "coinbase.com"),
    };

    private static (string, System.Text.RegularExpressions.Regex, string[]) Brand(string name, string words, params string[] domains) =>
        (name, new System.Text.RegularExpressions.Regex($@"\b({words})\b",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled), domains);

    private static string SenderDomain(string? email)
    {
        var e = (email ?? "").Trim().TrimEnd('>').ToLowerInvariant();
        var at = e.LastIndexOf('@');
        return at >= 0 ? e[(at + 1)..] : "";
    }

    /// <summary>
    /// The brand the sender's display name claims when the address isn't at
    /// that brand's domain; null when it claims none or the domain matches.
    /// </summary>
    public static string? ImpersonatedBrand(Message m)
    {
        var name = (m.Sender ?? "").Trim();
        if (name.Length == 0) return null;
        var domain = SenderDomain(m.SenderEmail);
        if (domain.Length == 0) return null;
        foreach (var (brand, pattern, domains) in Brands)
        {
            if (!pattern.IsMatch(name)) continue;
            if (domains.Any(d => domain == d || domain.EndsWith("." + d, StringComparison.Ordinal))) continue;
            return brand;
        }
        return null;
    }

    // Lowercase-I-uppercase ("BIack", "SingIe", "tooIs"), uppercase-l-uppercase
    // ("KEURlG"), or a bare "ls" for "Is". Case-sensitive on purpose.
    private static readonly System.Text.RegularExpressions.Regex LookAlikeWord =
        new(@"[a-z]I[a-z]|[A-Z]l[A-Z]|^ls$", System.Text.RegularExpressions.RegexOptions.Compiled);

    // Real CamelCase names that would otherwise match [a-z]I[a-z].
    private static readonly HashSet<string> LookAlikeExceptions = new(StringComparer.OrdinalIgnoreCase)
    {
        "linkedin", "mcintosh", "macintosh", "mcintyre", "mcilroy", "mcintire", "mcivor",
    };

    /// <summary>Number of words in subject / display name / sender local-part that use look-alike letters.</summary>
    public static int CountLookAlikeWords(Message m)
    {
        var local = (m.SenderEmail ?? "").Split('@')[0];
        var text = $"{m.Subject} {m.Sender} {local}";
        int n = 0;
        foreach (var raw in text.Split(new[] { ' ', '\t', ',', '.', ':', ';', '!', '?', '(', ')', '[', ']', '"', '\'', '-', '_', '/' },
                     StringSplitOptions.RemoveEmptyEntries))
        {
            if (LookAlikeExceptions.Contains(raw)) continue;
            if (LookAlikeWord.IsMatch(raw)) n++;
        }
        return n;
    }

    /// <summary>
    /// Match an email against a list of either full addresses ("foo@bar.com")
    /// or domain entries with leading "@" ("@bar.com"). Case-insensitive.
    /// </summary>
    private static bool IsSenderInList(string? email, IReadOnlyList<string> list)
    {
        if (string.IsNullOrWhiteSpace(email) || list.Count == 0) return false;
        var e = email.Trim();
        foreach (var entry in list)
        {
            if (string.IsNullOrWhiteSpace(entry)) continue;
            var t = entry.Trim();
            if (t.StartsWith("@"))
            {
                if (e.EndsWith(t, StringComparison.OrdinalIgnoreCase)) return true;
            }
            else
            {
                if (e.Equals(t, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        return false;
    }

    private static bool IsShouting(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        // Strip the standard reply/forward prefix so "RE: HELLO" still counts.
        var trimmed = s;
        while (true)
        {
            var orig = trimmed;
            if (trimmed.StartsWith("re:", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[3..].TrimStart();
            else if (trimmed.StartsWith("fw:", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[3..].TrimStart();
            else if (trimmed.StartsWith("fwd:", StringComparison.OrdinalIgnoreCase)) trimmed = trimmed[4..].TrimStart();
            if (trimmed == orig) break;
        }
        int letters = 0, upper = 0;
        foreach (var c in trimmed)
        {
            if (char.IsLetter(c))
            {
                letters++;
                if (char.IsUpper(c)) upper++;
            }
        }
        // Need a meaningful amount of text — short bursts like "OK" or "FYI"
        // don't qualify. >=6 letters and >=90% uppercase.
        return letters >= 6 && upper * 10 >= letters * 9;
    }

    private static bool HasExcessivePunctuation(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return false;
        int run = 1;
        for (int i = 1; i < s.Length; i++)
        {
            char c = s[i];
            if ((c == '!' || c == '?' || c == '$') && s[i] == s[i - 1])
            {
                run++;
                if (run >= 3) return true;
            }
            else
            {
                run = 1;
            }
        }
        return false;
    }

    private static bool HasMostlyNumericLocalPart(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return false;
        int at = email.IndexOf('@');
        if (at <= 0) return false;
        var local = email[..at];
        // Need at least 6 chars; "j2024" is fine, "j83274982" is suspect.
        if (local.Length < 6) return false;
        int digits = 0, letters = 0;
        foreach (var c in local)
        {
            if (char.IsDigit(c)) digits++;
            else if (char.IsLetter(c)) letters++;
        }
        // Trigger when at least 60% of alphanumerics are digits AND there's
        // a meaningful number of digits (>=4) so "h2g2" passes.
        return digits >= 4 && digits * 10 >= (digits + letters) * 6;
    }
}
