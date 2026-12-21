// FILE: tests/GreatEmailApp.Tests/SpamSenderChecksTests.cs
// Created: 2026-12-04 | Revised: 2026-12-04 | Rev: 1
// Changed by: Claude Opus 5.5 on behalf of James Reed
//
// 2026-12-04 spam rules: cleaned previews, brand + billing in the text, sender
// name vs address, "Hi jreed", "Dear Customer", empty subject. The four
// "should be spam" cases are the messages that reached the owner's Inbox.

using GreatEmailApp.Core.Spam;

namespace GreatEmailApp.Tests;

public class SpamSenderChecksTests
{
    private static readonly SpamFilter Filter = new();

    private static SpamContext Ctx(params string[] knownDomains) => new(
        new HashSet<string> { "jreed@fiksdit.com", "james@fiksdit.com" },
        new HashSet<string> { "fiksdit.com" },
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "james", "reed" },
        d => knownDomains.Contains(d));

    // ---- the four that got through ----

    [Fact]
    public void NortonInvoice_FromUnrelatedDomain_IsSpam()
    {
        var m = Make.Msg("Allanah", "aahr@aesaprepacademy.com", subject: "",
            preview: "Hello there, Dear Norton Life-Lock Service User . The billing invoice has been successfully created. Kindly check the information below for");
        Assert.Equal(SpamKind.Spam, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    // ---- FIX-2026-12-21-003: IRS / Social Security from a non-.gov address ----

    [Fact]
    public void IrsRefund_FromServermail_IsSpam()
    {
        // The 2026-12-21 email that scored only 50 (Suspicious).
        var m = Make.Msg("E-Doc System | fiksdit.com", "vm-jreed@servermail.com",
            "IRS Direct Deposit – Refund Payment Information",
            "\"Internal Revenue Service(IRS) \" requests your signature on IRS direct deposit Review and sign Please review and complete.");
        var v = Filter.Classify(m, new SpamFilterConfig(), Ctx());
        Assert.Equal(SpamKind.Spam, v.Kind);
        Assert.Contains(v.Reasons, r => r.Contains("not a .gov address"));
    }

    [Fact]
    public void SocialSecurityStatement_FromUnknownDomain_IsSpam() =>
        Assert.Equal("Social Security (SSA)", SpamFilter.GovernmentInTextWithMoney(
            "Your Social Security earnings statement is ready", "admin@randomhost.co"));

    [Fact]
    public void IrsPayment_FromKnownPayrollCompany_IsNotDecisive()
    {
        var m = Make.Msg("Homebase Payroll", "payroll@joinhomebase.com",
            "Your IRS payment was submitted", "We submitted your federal tax payment to the IRS.");
        var v = Filter.Classify(m, new SpamFilterConfig(), Ctx("joinhomebase.com"));
        Assert.NotEqual(SpamKind.Spam, v.Kind);
        Assert.DoesNotContain(v.Reasons, r => r.Contains("not a .gov address"));
    }

    [Fact]
    public void GovernmentSender_OrNoMoneyWords_NotMatched()
    {
        Assert.Null(SpamFilter.GovernmentInTextWithMoney("Your IRS refund was issued", "noreply@irs.gov"));
        Assert.Null(SpamFilter.GovernmentInTextWithMoney("Your refund status", "x@dor.mo.gov"));
        Assert.Null(SpamFilter.GovernmentInTextWithMoney("IRS issues new guidance on mileage rates", "news@accountingtoday.com"));
        Assert.Null(SpamFilter.GovernmentInTextWithMoney("First payment received", "a@b.com")); // "first" isn't "irs"
    }

    [Fact]
    public void CloudStorageFinalNotice_IsSpam()
    {
        var m = Make.Msg("Account Guard", "support@londontheatredirect.com", "Final notice: Secure your cloud archive now",
            "Cloud Storage Alert Your 250 GB Storage Plan status update: review billing details and keep your cloud files accessible. ͏ ‌ ­");
        Assert.Equal(SpamKind.Spam, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void HoneyMemoryCure_IsSpam()
    {
        var m = Make.Msg("Morning Clarity Note", "support@freckledpoppy.com", "How honey and cinnamon are examined in memory discussions",
            "Special Report: MemoHoney CNN Health: Steve Martin reveals the 2-ingredient honey remedy reversing memory loss in days...");
        Assert.Equal(SpamKind.Spam, Filter.Classify(m, new SpamFilterConfig(), Ctx()).Kind);
    }

    [Fact]
    public void PrimeStore_RawHtmlPreview_StillGetsTheNameCheck()
    {
        var m = Make.Msg("Prime Store", "info@illmakeyoumoney.com", "It's Here! Cyber Monday Deals Are Live",
            "<!DOCTYPE html> <html lang=\"en\"> <head> <meta charset=\"UTF-8\"> <title>x</title></head>");
        var v = Filter.Classify(m, new SpamFilterConfig(), Ctx());
        Assert.Contains(v.Reasons, r => r.StartsWith(SpamFilter.NameMismatchReasonPrefix));
        // Supporting evidence only: the name check alone doesn't make it spam.
        Assert.NotEqual(SpamKind.Spam, v.Kind);
        Assert.DoesNotContain(v.Reasons, r => r.Contains("DOCTYPE", StringComparison.OrdinalIgnoreCase));
    }

    // ---- preview clean-up ----

    [Fact]
    public void CleanPreview_StripsHtml_Entities_AndPadding()
    {
        var p = "<!DOCTYPE html><html><head><style>.a{color:red}</style></head><body><p>Save&nbsp;20% &amp; more</p>͏‌­ &zwnj;</body></html>";
        Assert.Equal("Save 20% & more", SpamText.CleanPreview(p)); // &nbsp; collapses to a plain space
    }

    [Fact]
    public void CleanPreview_LeavesPlainText() =>
        Assert.Equal("Are you planning to go near the Grand Canyon?",
            SpamText.CleanPreview("Are you planning to go near the  Grand Canyon?"));

    // ---- sender name vs address: the exceptions ----

    [Theory]
    [InlineData("Lenovo Channel Chatter", "lpncomms@lph.lenovo.com")]   // company in the domain
    [InlineData("Jacob Ewing", "jewing@batteriesplus.com")]              // surname in the local part
    [InlineData("Moe Asim", "moeasim@myrepairapp.com")]
    [InlineData("Fiks'd IT", "info@fiksdit.com")]                        // own domain
    [InlineData("Cat Reed", "shadodragonette@yahoo.com")]                // shared mailbox provider
    [InlineData("Riwaj Adhikari", "x@teammobilesentrix.reamaze.com")]    // help-desk platform
    [InlineData("PayPal Credit", "x@emails.synchrony.com")]              // billing platform
    [InlineData("Support Team", "help@whatever.io")]                     // only noise words: no claim
    [InlineData("AT&T Business", "business@responses.att-mail.com")]
    [InlineData("orders@digikey.com", "orders@digikey.com")]             // no real display name
    [InlineData("LifeLock", "no-reply@myidentity.norton.com")]          // brand at its own domain
    public void NameCheck_DoesNotFire(string name, string email) =>
        Assert.Null(SpamFilter.NameMismatchDomain(name, email, Ctx()));

    [Fact]
    public void NameCheck_SkipsKnownCompanies() =>
        Assert.Null(SpamFilter.NameMismatchDomain("NRS", "marketing@nwida.org", Ctx("nwida.org")));

    [Theory]
    [InlineData("Account Guard", "support@londontheatredirect.com")]
    [InlineData("Nora Wang", "sales10@buytinn.cn")]
    [InlineData("Volcemall Message", "Information@emailrelay.com")]
    public void NameCheck_Fires(string name, string email) =>
        Assert.NotNull(SpamFilter.NameMismatchDomain(name, email, Ctx()));

    // ---- greetings ----

    [Fact]
    public void GreetingByAddressLocalPart_Counts_ButRealNameDoesNot()
    {
        Assert.Equal("jreed", SpamFilter.GreetsOwnLocalPart("Hi jreed, following up", Ctx()));
        Assert.Null(SpamFilter.GreetsOwnLocalPart("Hi James, following up", Ctx()));
    }

    [Fact]
    public void GreetingCheck_WaitsForTheUsersNames()
    {
        var noNames = Ctx() with { OwnNameWords = new HashSet<string>() };
        Assert.Null(SpamFilter.GreetsOwnLocalPart("Hi james, following up", noNames));
    }

    [Fact]
    public void DearCustomer_FromKnownCompany_IsNotCounted()
    {
        var m = Make.Msg("Apple", "no_reply@email.apple.com", "Your receipt", "Dear Customer, thank you for your purchase.");
        Assert.DoesNotContain(Filter.Classify(m, new SpamFilterConfig(), Ctx("email.apple.com")).Reasons,
            r => r.StartsWith("Generic greeting"));
        Assert.Contains(Filter.Classify(m, new SpamFilterConfig(), Ctx()).Reasons,
            r => r.StartsWith("Generic greeting"));
    }

    // ---- brand + billing in the text ----

    [Fact]
    public void BrandAndBilling_FromTheBrandsOwnDomain_IsFine()
    {
        Assert.Null(SpamFilter.BrandInTextWithBilling("Upcoming changes to your Microsoft 365 subscription",
            "Microsoft365@emailnotifications.microsoft.com"));
        Assert.Null(SpamFilter.BrandInTextWithBilling("Receipt for your payment to PayPal Credit",
            "paypalcreditcustomercare@mail.synchronybank.com"));
        Assert.Equal("Norton", SpamFilter.BrandInTextWithBilling("Norton Life-Lock billing invoice", "a@b.com"));
    }

    [Fact]
    public void BrandWithoutBilling_IsNotCounted() =>
        Assert.Null(SpamFilter.BrandInTextWithBilling("Our new Norton 360 review is out", "news@techsite.com"));

    // ---- no context: old behaviour ----

    [Fact]
    public void WithoutContext_SenderChecksAreSkipped()
    {
        var m = Make.Msg("Account Guard", "support@londontheatredirect.com", "Hello", "Hi jreed");
        Assert.DoesNotContain(Filter.Classify(m, new SpamFilterConfig()).Reasons,
            r => r.StartsWith(SpamFilter.NameMismatchReasonPrefix) || r.StartsWith("Greets you"));
    }

    // ---- learning model retrains after the tokenizer change ----

    [Fact]
    public void OldModelFile_LoadsUntrained()
    {
        var path = Path.Combine(Path.GetTempPath(), $"tgea-model-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"SpamDocs\":50,\"HamDocs\":50,\"SpamCounts\":{\"html\":40},\"HamCounts\":{},\"TrainedAt\":\"2026-12-02T00:00:00Z\"}");
            var m = SpamLearningModel.Load(path);
            Assert.Null(m.Status.TrainedAt);
            Assert.False(m.Status.IsReady);
        }
        finally { File.Delete(path); }
    }
}

public class SpamHtmlPreviewTokenTests
{
    [Fact]
    public void HtmlPreview_AddsMarkerToken_NotTags()
    {
        var m = Make.Msg("PopSockets", "rep@popsockets.com", "New arrivals",
            "<!DOCTYPE html> <html lang=\"en\"> <head> <meta charset=\"UTF-8\"> <title>x</title></head><body>Shop now</body>");
        var t = SpamLearningModel.Tokenize(m, new HashSet<string>());
        Assert.Contains("feat:htmlpreview", t);
        Assert.DoesNotContain("doctype", t);
        Assert.Contains("shop", t);
    }
}

public class SpamPreviewLinkTests
{
    [Fact]
    public void BracketedLinks_AreKept()
    {
        var p = "<https://www.zoom.us/meeting/abc> You have a new voicemail";
        Assert.Equal(p, SpamText.CleanPreview(p));
        Assert.False(SpamText.LooksLikeHtml(p));
    }
}
