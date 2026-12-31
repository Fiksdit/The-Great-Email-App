// FILE: src/GreatEmailApp.Core/Spam/SpamFilter.cs
// Created: 2026-05-15 | Revised: 2026-12-31 | Rev: 7
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 7: a sender name that claims the user's own domain from another address is
// decisive; "Hi ," (a mass mail with the name missing) supports; ".com" in a
// sender name no longer counts as matching the address (FIX-2026-12-31-001).
// GitHub threads aren't fake replies, and IsOwnDeviceMail spots a customer
// writing about their own device (FIX-2026-12-31-002).
// Rev 6: cold-pitch checks (FIX-2026-12-22-001): unsigned mail from an unknown
// company, a fake "Re:" with no reply headers, and loan / follower pitch words.
// Each is supporting (40); two together reach the default threshold.
// Rev 5: IRS / Social Security + money words from a non-.gov address is
// decisive unless the sender's domain is one the user knows (FIX-2026-12-21-003).
// Rev 4: scores the cleaned preview (SpamText); brand + billing in the text;
// with a SpamContext, sender name vs address, "Hi jreed" and "Dear Customer"
// checks; empty subject. Norton pattern takes "Life-Lock".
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

    // Added 2026-12-04 from the owner's heuristics, measured on 853 spam /
    // 10,943 filed good messages (see each rule for its numbers).
    private const int NameMismatch            = 35;  // supporting, not decisive: 7.4% spam / 0.5% good
    private const int OwnLocalPartGreeting    = 50;  // "Hi jreed": 11 spam / 1 good
    private const int GenericSalutation       = 25;  // "Dear Customer" from an unknown domain
    private const int BrandInTextBilling      = 50;  // brand + billing words in subject/preview, wrong domain
    private const int EmptySubject            = 10;

    // Added 2026-12-22 (FIX-2026-12-22-001), measured on 3,956 filed good
    // messages since June. Supporting only: any two reach the threshold.
    private const int UnsignedUnknownSender   = 40;  // dkim=none: 151 good, all but ~10 from 2 known Federated domains
    private const int FakeReply               = 40;  // "Re:" with no In-Reply-To/References: 8 good (5 eBay / own domain)
    private const int PitchWordsSubject       = 40;  // "followers", "line of credit", "funding"...
    private const int PitchWordsPreview       = 25;

    // Added 2026-12-31 (FIX-2026-12-31-001), measured on 12,710 messages.
    private const int OwnDomainImpersonation  = 80;  // "fiksdit.com" at stroelife.com: 3 spam / 0 good
    private const int BlankGreeting           = 40;  // "Hi , ...": 11 spam / 0 good from unknown companies

    /// <summary>The reason text the name check adds; the engine looks for this prefix.</summary>
    public const string NameMismatchReasonPrefix = "Sender name doesn't match the address";

    public SpamVerdict Classify(Message message, SpamFilterConfig config) =>
        Classify(message, config, null);

    public SpamVerdict Classify(Message message, SpamFilterConfig config, SpamContext? context)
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
        // Readable text only: ~37% of previews arrive as raw HTML (SpamText).
        var preview = SpamText.CleanPreview(message.Preview);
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
        // 4g. The same brand check on the subject and preview, when they also
        // talk billing ("Dear Norton Life-Lock Service User. The billing
        // invoice has been created" from aesaprepacademy.com, 2026-12-04).
        // Billing words required: brands are mentioned in plenty of good mail.
        // Without the domain check this hit 62 good messages (PayPal Credit via
        // Synchrony, Microsoft 365 notices); the brand domain list excludes them.
        // 4g'. Government agencies (IRS, Social Security) talking money from a
        // non-.gov address are decisive: "IRS Direct Deposit – Refund Payment
        // Information" from vm-jreed@servermail.com (2026-12-21) scored only 50
        // here. Real tax/payroll senders the user knows are exempt.
        else if (GovernmentInTextWithMoney($"{subject} {preview}", senderEmail) is { } agency
                 && (context is null || !context.IsKnownCompanyDomain(SenderDomain(senderEmail))))
        {
            score += BrandImpersonation;
            reasons.Add($"Mentions {agency} and money, but the address is at {SenderDomain(senderEmail)}, not a .gov address");
        }
        else if (BrandInTextWithBilling($"{subject} {preview}", senderEmail) is { } textBrand)
        {
            score += BrandInTextBilling;
            reasons.Add($"Mentions {textBrand} and billing, but the address is at {SenderDomain(senderEmail)}");
        }

        // 4h. No subject at all — rare in real mail (2 of 10,943 filed messages).
        if (subject.Length == 0)
        {
            score += EmptySubject;
            reasons.Add("No subject");
        }

        // 4i–4k need to know who the user is (built by the engine).
        if (context is not null)
        {
            // 4i. The display name names a company the address doesn't belong
            // to ("Account Guard" at londontheatredirect.com, "Morning Clarity
            // Note" at freckledpoppy.com). Real senders nearly always carry
            // their own name in the address; the exceptions — help-desk and
            // billing platforms, people on Gmail/Yahoo, companies the user
            // knows — are skipped. Supporting evidence only: real companies
            // sometimes send under a product name ("Fusion" at autodesk.com).
            if (NameMismatchDomain(senderName, senderEmail, context) is { } domain)
            {
                score += NameMismatch;
                reasons.Add($"{NameMismatchReasonPrefix} (\"{senderName}\" at {domain})");
            }

            // 4i'. The display name is the user's own domain, from an address
            // somewhere else ("fiksdit.com" <edna@stroelife.com>, "Password
            // Expiry Notice"): phishing for the mailbox password. Decisive.
            if (ClaimsOwnDomain(senderName, senderEmail, context) is { } ownDomain)
            {
                score += OwnDomainImpersonation;
                reasons.Add($"Sender name claims {ownDomain}, but the address is at {SenderDomain(senderEmail)}");
            }

            // 4j. Greets the user by an address local part that isn't their
            // name ("Hi jreed" — buyers of scraped address lists). Names the
            // user really signs with (from Sent mail) don't count.
            if (GreetsOwnLocalPart($"{subject} {Head(preview, 200)}", context) is { } local)
            {
                score += OwnLocalPartGreeting;
                reasons.Add($"Greets you as \"{local}\" (your address, not your name)");
            }

            // 4k. "Dear Customer / Sir / Valued Member" from a company the user
            // doesn't know. Real Apple mail does this (61 filed messages), so a
            // known company domain is exempt.
            if (GenericGreeting.IsMatch($"{subject} {Head(preview, 200)}")
                && !context.IsKnownCompanyDomain(SenderDomain(senderEmail)))
            {
                score += GenericSalutation;
                reasons.Add("Generic greeting (\"Dear Customer\", \"Sir\")");
            }
        }

        // 4l–4n: cold pitches ("Re: James, quick question" — "does your
        // business need capital?" from shieldsmartnetwork.co; "your followers"
        // from thetrendgramconnect.co, 2026-12-22). They pose as nothing, so
        // none of the checks above fire. A company the user knows is exempt.
        var domainKnown = SenderDomain(senderEmail) is var sd
            && (sd.Length == 0 || (context?.OwnDomains.Contains(sd) ?? false)
                || (context?.IsKnownCompanyDomain(sd) ?? false));
        if (!domainKnown)
        {
            // 4l. Not DKIM-signed at all. Real companies sign their mail.
            if (message.DkimSigned == false)
            {
                score += UnsignedUnknownSender;
                reasons.Add($"Not signed (no DKIM) and from {SenderDomain(senderEmail)}, a company you don't get mail from");
            }

            // 4m. "Re:" on a message that isn't a reply to anything.
            // eBay member messages and GitHub threads do this legitimately.
            if (message.IsReply == false && ReplyPrefix.IsMatch(subject) && !IsEbayMember(senderEmail)
                && !AtDomain(SenderDomain(senderEmail), GitHubDomains))
            {
                score += FakeReply;
                reasons.Add("Subject says \"Re:\" but it isn't a reply to anything");
            }

            // 4n. Loan and follower pitches.
            if (PitchWords.Match(subject) is { Success: true } ps)
            {
                score += PitchWordsSubject;
                reasons.Add($"Subject pitches \"{ps.Value}\"");
            }
            else if (PitchWords.Match(Head(preview, 300)) is { Success: true } pp)
            {
                score += PitchWordsPreview;
                reasons.Add($"Preview pitches \"{pp.Value}\"");
            }

            // 4o. "Hi , our CEO asked me..." — a mass mail whose name field came
            // out empty. People who write by hand don't do this.
            if (BlankGreetingStart.IsMatch(preview))
            {
                score += BlankGreeting;
                reasons.Add("Greeting has no name (\"Hi ,\")");
            }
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

    private static readonly System.Text.RegularExpressions.Regex ReplyPrefix = new(
        @"^\s*(re|aw)\s*:", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    internal static readonly System.Text.RegularExpressions.Regex PitchWords = new(
        @"\b(followers|line of credit|(business |fast )?funding|business capital|working capital|need capital|cash advance|business loans?|(see )?what you qualify for|could qualify for)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    // The space before the comma is the empty name; "Hi, James" doesn't match.
    private static readonly System.Text.RegularExpressions.Regex BlankGreetingStart = new(
        @"^\W*(hi|hello|hey|dear|greetings)\s+[,!]", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The user's own domain named in the display name of mail from somewhere else, or null.</summary>
    private static string? ClaimsOwnDomain(string senderName, string senderEmail, SpamContext ctx)
    {
        var domain = SenderDomain(senderEmail);
        if (domain.Length == 0 || AtDomain(domain, ctx.OwnDomains) || AtDomain(domain, SendOnBehalfPlatforms)
            || ctx.IsKnownCompanyDomain(domain)) return null;
        return ctx.OwnDomains.FirstOrDefault(d => !SharedMailDomains.Contains(d)
            && System.Text.RegularExpressions.Regex.IsMatch(senderName,
                $@"(?<![\w.-]){System.Text.RegularExpressions.Regex.Escape(d)}(?![\w-])",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    }

    private static readonly string[] GitHubDomains = { "github.com" };

    private static readonly System.Text.RegularExpressions.Regex OwnDevice = new(
        @"\bmy\s+(?:[\w'’-]+\s+){0,3}(phone|iphone|ipad|ipod|macbook|mac|laptop|computer|pc|tablet|nintendo|switch|xbox|playstation|ps[345]|console|watch|screen|galaxy|samsung|pixel|battery|controller|hard drive|repair|device)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// Someone on a personal mailbox (Gmail, Hotmail...) writing about their own
    /// device: "I brought in my Nintendo Switch". That's a repair customer. The
    /// learning filter stays out of it, since it knows few customer emails and
    /// their everyday wording is common in pitches (FIX-2026-12-31-002).
    /// </summary>
    public static bool IsOwnDeviceMail(Message m) =>
        SharedMailDomains.Contains(SenderDomain(m.SenderEmail))
        && OwnDevice.IsMatch($"{m.Subject} {SpamText.CleanPreview(m.Preview)}");

    private static bool IsEbayMember(string email)
    {
        var d = SenderDomain(email);
        return d.StartsWith("members.ebay.", StringComparison.Ordinal);
    }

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
            "sharepoint.com", "outlook.com", "live.com", "xbox.com", "microsoftrewards.com", "microsoftadvertising.com", "microsoft"), // "microsoft" = the .microsoft TLD (teams.mail.microsoft)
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
        Brand("Norton", @"norton\s?(360|antivirus|security)|norton\s?life-?\s?lock|life-?lock", "norton.com", "nortonlifelock.com", "gen.digital"),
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

    private static bool AtDomain(string domain, IEnumerable<string> domains) =>
        domains.Any(d => domain == d || domain.EndsWith("." + d, StringComparison.Ordinal));

    private static readonly System.Text.RegularExpressions.Regex BillingWords = new(
        @"\b(invoice|billing|subscription|renewal|auto-?renew(al)?|charged|payment)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// The brand named in <paramref name="text"/> when it also uses billing
    /// words and the sender isn't at that brand's domain; null otherwise.
    /// </summary>
    public static string? BrandInTextWithBilling(string text, string? senderEmail)
    {
        if (string.IsNullOrWhiteSpace(text) || !BillingWords.IsMatch(text)) return null;
        var domain = SenderDomain(senderEmail);
        if (domain.Length == 0) return null;
        foreach (var (brand, pattern, domains) in Brands)
            if (pattern.IsMatch(text) && !AtDomain(domain, domains)) return brand;
        return null;
    }

    private static readonly HashSet<string> GovernmentBrands = new() { "the IRS", "Social Security (SSA)" };

    private static readonly System.Text.RegularExpressions.Regex GovMoneyWords = new(
        @"\b(refunds?|deposits?|payments?|paid|statements?|earnings?|benefits?|tax\s+returns?|stimulus|owed?|balance|penalt(y|ies)|invoice|billing)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>
    /// "the IRS" / "Social Security (SSA)" when <paramref name="text"/> names one
    /// of them with money words and the sender isn't at its .gov domain; null
    /// otherwise. FIX-2026-12-21-003.
    /// </summary>
    public static string? GovernmentInTextWithMoney(string text, string? senderEmail)
    {
        if (string.IsNullOrWhiteSpace(text) || !GovMoneyWords.IsMatch(text)) return null;
        var domain = SenderDomain(senderEmail);
        if (domain.Length == 0 || domain.EndsWith(".gov", StringComparison.Ordinal)) return null;
        foreach (var (brand, pattern, domains) in Brands)
            if (GovernmentBrands.Contains(brand) && pattern.IsMatch(text) && !AtDomain(domain, domains)) return brand;
        return null;
    }

    // Shared mailbox providers: an individual's address there says nothing
    // about their name ("Cat Reed" <shadodragonette@yahoo.com>). Also used by
    // the engine: one trusted gmail.com friend doesn't make gmail.com known.
    internal static readonly HashSet<string> SharedMailDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "yahoo.com", "ymail.com", "rocketmail.com",
        "outlook.com", "hotmail.com", "live.com", "msn.com", "passport.com",
        "aol.com", "icloud.com", "me.com", "mac.com", "protonmail.com", "proton.me",
        "pm.me", "gmx.com", "gmx.net", "mail.com", "zoho.com", "yandex.com",
        "comcast.net", "att.net", "sbcglobal.net", "verizon.net", "bellsouth.net",
        "cox.net", "charter.net", "earthlink.net", "fastmail.com", "hey.com",
    };

    // Platforms that send on a company's behalf, so the display name is the
    // customer's, not the platform's: help desks, billing, e-signature,
    // shipping, store and mailing services. From the owner's filed mail that
    // failed the name check (Reamaze for MobileSentrix, RepairShopr, Stripe,
    // Synchrony for PayPal Credit, ShipStation, Adobe Sign ...).
    private static readonly string[] SendOnBehalfPlatforms =
    {
        "reamaze.com", "repairshopr.com", "stripe.com", "podia.com", "facebookmail.com",
        "quickbooks.com", "intuit.com", "synchrony.com", "synchronybank.com", "zendesk.com",
        "freshdesk.com", "helpscout.net", "intercom-mail.com", "hubspotemail.net",
        "mailchimpapp.net", "mcsv.net", "sendgrid.net", "amazonses.com", "smile.io",
        "squareup.com", "shopify.com", "docusign.net", "adobesign.com", "echosign.com",
        "shipstation.com", "paypal.com", "google.com", "usbank.com", "linkedin.com", "github.com",
    };

    // Words in a display name that say nothing about who the sender is.
    private static readonly HashSet<string> NameNoiseWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "from", "team", "support", "info", "store", "shop", "news",
        "mail", "email", "service", "services", "customer", "care", "official", "inc", "llc",
        "ltd", "corp", "via", "notification", "notifications", "alerts", "alert", "noreply",
        "reply", "your", "you", "our", "account", "accounts", "department", "dept", "group",
        // Domain endings: "fiksdit.com" at stroelife.com "matched" on "com".
        "com", "net", "org", "www",
        "center", "centre", "online", "update", "updates", "note", "daily", "weekly", "business",
    };

    private static string Letters(string s) =>
        new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// The sender's domain when the display name shares nothing with the
    /// address — no name word (first five letters) in the local part or
    /// domain, no initials in the domain. Null when they match or the check
    /// doesn't apply (no name, the user's own or a shared mailbox domain, a
    /// send-on-behalf platform, or a company the user knows).
    /// </summary>
    internal static string? NameMismatchDomain(string senderName, string senderEmail, SpamContext ctx)
    {
        var name = (senderName ?? "").Trim().Trim('"', '\'');
        var addr = (senderEmail ?? "").Trim().ToLowerInvariant();
        var at = addr.LastIndexOf('@');
        if (name.Length == 0 || at <= 0 || at == addr.Length - 1) return null;
        if (name.Equals(addr, StringComparison.OrdinalIgnoreCase)) return null;
        var domain = addr[(at + 1)..];
        if (ctx.OwnDomains.Contains(domain) || SharedMailDomains.Contains(domain)) return null;
        if (AtDomain(domain, SendOnBehalfPlatforms)) return null;
        if (ctx.IsKnownCompanyDomain(domain)) return null;
        // A brand name at one of that brand's own domains ("LifeLock" at
        // myidentity.norton.com) is a match, whatever the letters say.
        if (Brands.Any(b => b.Pattern.IsMatch(name) && AtDomain(domain, b.Domains))) return null;

        var hay = Letters(addr[..at]) + " " + Letters(domain);
        var whole = Letters(name);
        if (whole.Length >= 3 && hay.Contains(whole[..Math.Min(6, whole.Length)], StringComparison.Ordinal)) return null;

        var words = System.Text.RegularExpressions.Regex.Matches(name.ToLowerInvariant().Replace("'", ""), "[a-z0-9]+")
            .Select(m => m.Value)
            .Where(w => w.Length >= 3 && !NameNoiseWords.Contains(w))
            .ToList();
        if (words.Count == 0) return null; // only noise words ("Support Team"): no claim to check
        if (words.Any(w => hay.Contains(w[..Math.Min(5, w.Length)], StringComparison.Ordinal))) return null;
        var initials = string.Concat(words.Select(w => w[0]));
        if (initials.Length >= 2 && Letters(domain).Contains(initials, StringComparison.Ordinal)) return null;
        return domain;
    }

    private static readonly System.Text.RegularExpressions.Regex GenericGreeting = new(
        @"\b(dear|hello|hi)\s+(sir|madam|sir/madam|customer|valued customer|user|member|valued member|client|account holder|beneficiary|service user)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

    /// <summary>The own-address local part the text greets the user by, when it isn't one of their name words.</summary>
    internal static string? GreetsOwnLocalPart(string text, SpamContext ctx)
    {
        // Until the Sent scan has learned the user's names, "Hi james" can't be
        // told apart from "Hi jreed" — stay out rather than flag real mail.
        if (ctx.OwnNameWords.Count == 0) return null;
        foreach (var address in ctx.OwnAddresses)
        {
            var local = (address ?? "").Split('@')[0].Trim().ToLowerInvariant();
            if (local.Length < 3 || ctx.OwnNameWords.Contains(local)) continue;
            var pattern = $@"\b(hi|hello|dear|hey|greetings|attention)\b[\s,:]*{System.Text.RegularExpressions.Regex.Escape(local)}\b";
            if (System.Text.RegularExpressions.Regex.IsMatch(text, pattern, System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return local;
        }
        return null;
    }

    private static string Head(string s, int n) => s.Length <= n ? s : s[..n];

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
