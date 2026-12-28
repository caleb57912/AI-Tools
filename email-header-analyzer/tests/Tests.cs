using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// Runs the app's checks on made-up emails and prints PASS or FAIL for each.
// Add a folder name to also open the window, use it, and save pictures of it there: Tests.exe C:\some\folder
// Add the word hidden after that to test the window without it ever appearing on the screen
static class Tests
{
    static int failed, passed;

    const string Gmail = @"Delivered-To: sam@gmail.com
Received: by 2002:a05:6000:1234:b0:123:4567:89ab with SMTP id a1csp123456wrx;
        Tue, 1 Dec 2026 06:15:09 -0800 (PST)
X-Received: by 2002:a17:902:c94b:b0:1 with SMTP id i11;
        Tue, 01 Dec 2026 06:15:08 -0800 (PST)
ARC-Authentication-Results: i=1; mx.google.com;
       dkim=pass header.i=@example.com header.s=s1 header.b=abc;
       spf=pass smtp.mailfrom=bounce@mailer.example.net
Return-Path: <bounce@mailer.example.net>
Received: from out1.mailer.example.net (out1.mailer.example.net. [198.51.100.7])
        by mx.google.com with ESMTPS id x1si123.2026.12.01.06.15.08
        for <sam@gmail.com>
        (version=TLS1_3 cipher=TLS_AES_256_GCM_SHA384 bits=256/256);
        Tue, 01 Dec 2026 06:15:08 -0800 (PST)
Received-SPF: pass (google.com: domain of bounce@mailer.example.net designates 198.51.100.7 as permitted sender) client-ip=198.51.100.7;
Authentication-Results: mx.google.com;
       dkim=pass header.i=@mailer.example.net header.s=x header.b=def;
       dkim=pass header.i=@example.com header.s=s1 header.b=abc;
       spf=pass (google.com: domain of bounce@mailer.example.net designates 198.51.100.7 as permitted sender) smtp.mailfrom=bounce@mailer.example.net;
       dmarc=pass (p=REJECT sp=REJECT dis=NONE) header.from=example.com
Received: from app-7 (unknown [10.2.3.4])
        by out1.mailer.example.net (Postfix) with ESMTP id 4F1
        for <sam@gmail.com>; Tue,  1 Dec 2026 14:15:06 +0000 (UTC)
From: =?UTF-8?Q?Caf=C3=A9_Example?= <news@example.com>
To: sam@gmail.com
Subject: =?UTF-8?B?WW91ciBEZWNlbWJlciA=?= =?UTF-8?B?bmV3c2xldHRlcg==?=
Date: Tue, 1 Dec 2026 14:15:05 +0000
Message-ID: <1@example.com>";

    const string Microsoft365 = @"Received: from BN0PR01MB0001.prod.exchangelabs.com (2603:10b6:408:1::10) by
 DM6PR01MB0002.prod.exchangelabs.com with HTTPS; Tue, 1 Dec 2026 15:00:09 +0000
Received: from BN0NAM01FT001.eop-nam01.prod.protection.outlook.com
 (2603:10b6:1:5::20) by BN0PR01MB0001.outlook.office365.com
 (2603:10b6:408:1::10) with Microsoft SMTP Server (version=TLS1_3,
 cipher=TLS_AES_256_GCM_SHA384) id 15.20.1; Tue, 1 Dec 2026 15:00:08 +0000
Authentication-Results: spf=fail (sender IP is 203.0.113.66)
 smtp.mailfrom=example.org; dkim=none (message not signed)
 header.d=none;dmarc=fail action=quarantine
 header.from=example.org;compauth=fail reason=000
Received-SPF: Fail (protection.outlook.com: domain of example.org does not
 designate 203.0.113.66 as permitted sender)
Received: from vps.example.net (203.0.113.66) by
 BN0NAM01FT001.mail.protection.outlook.com (10.13.176.1) with Microsoft SMTP
 Server id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:05 +0000
From: ""Example Bank billing@example.org"" <billing@example.org>
Reply-To: helpdesk@example.net
To: sam@example.com
Subject: Your account is locked
Date: Mon, 23 Nov 2026 09:00:00 +0000
Message-ID: <2@vps.example.net>
X-Forefront-Antispam-Report:
 CIP:203.0.113.66;CTRY:US;LANG:en;SCL:8;SRV:;IPV:NLI;SFV:SPM;H:vps.example.net;PTR:;CAT:HPHISH;SFS:(1);DIR:INB;
X-Microsoft-Antispam: BCL:0;";

    // Sender to Microsoft 365, to Inky, and back to Microsoft 365. No real Inky email was available, so its layout is made up from the documentation.
    const string Inky = @"Received: from BN0PR01MB0001.prod.exchangelabs.com (2603:10b6:408:1::10) by
 DM6PR01MB0002.prod.exchangelabs.com with HTTPS; Tue, 1 Dec 2026 15:00:20 +0000
ARC-Seal: i=2; a=rsa-sha256; s=arcselector10001; d=microsoft.com; cv=pass; b=abc=
ARC-Authentication-Results: i=2; mx.microsoft.com 1; spf=fail (sender ip is
 100.24.129.5) smtp.rcpttodomain=example.com smtp.mailfrom=example.org;
 dmarc=fail (p=none sp=none pct=100) action=none header.from=example.org;
 dkim=fail (body hash did not verify) header.d=example.org; arc=pass (0 oda=0 ltdi=1
 spf=[1,1,smtp.mailfrom=example.org] dkim=[1,1,header.d=example.org]
 dmarc=[1,1,header.from=example.org])
Authentication-Results: spf=fail (sender IP is 100.24.129.5)
 smtp.mailfrom=example.org; dkim=fail (body hash did not verify)
 header.d=example.org;dmarc=fail action=none header.from=example.org;compauth=fail reason=001
Received: from ipw.inkyphishfence.com (100.24.129.5) by
 MN0PEPF00000001.mail.protection.outlook.com (10.167.1.1) with Microsoft SMTP
 Server id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:15 +0000
Received: from CH0PR01CU001.outbound.protection.outlook.com (mail-xx1.outbound.protection.outlook.com [40.107.1.1])
 by ipw.inkyphishfence.com (Postfix) with ESMTPS id 1; Tue, 1 Dec 2026 15:00:12 +0000 (UTC)
ARC-Seal: i=1; a=rsa-sha256; s=arcselector10001; d=microsoft.com; cv=none; b=abc=
ARC-Authentication-Results: i=1; mx.microsoft.com 1; spf=pass (sender ip is
 198.51.100.9) smtp.rcpttodomain=example.com smtp.mailfrom=example.org;
 dmarc=pass (p=none sp=none pct=100) action=none header.from=example.org;
 dkim=pass (signature was verified) header.d=example.org; arc=none
Received: from mail.example.org (198.51.100.9) by
 BN0NAM01FT001.mail.protection.outlook.com (10.13.176.1) with Microsoft SMTP
 Server id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:05 +0000
From: Sam <sam@example.org>
To: lee@example.com
Subject: Work order
Date: Tue, 1 Dec 2026 15:00:00 +0000
Message-ID: <3@example.org>
X-Forefront-Antispam-Report: CIP:100.24.129.5;CTRY:US;SCL:-1;SFV:SKN;H:ipw.inkyphishfence.com;CAT:NONE;DIR:INB;";

    // Made up: a script hands the email to another company's Microsoft 365, which relays it to the
    // recipient's Microsoft 365, then Inky, then back. The first server fails and the relay passes.
    const string Relayed = @"Received: from CH5PR01MB0001.prod.outlook.com (::1) by
 DM0PR01MB0009.prod.outlook.com with HTTPS; Tue, 1 Dec 2026 15:00:57 +0000
Received: from MN0P01CA0001.prod.outlook.com (2603:10b6:1:1::24) by
 CH5PR01MB0001.prod.outlook.com (2603:10b6:610:1::1) with Microsoft SMTP
 Server (version=TLS1_3, cipher=TLS_AES_256_GCM_SHA384) id 15.20.1; Tue, 1 Dec 2026 15:00:35 +0000
ARC-Seal: i=3; a=rsa-sha256; s=arcselector10001; d=microsoft.com; cv=pass; b=abc=
ARC-Authentication-Results: i=3; mx.microsoft.com 1; spf=fail (sender ip is
 100.24.129.5) smtp.rcpttodomain=contoso.example smtp.mailfrom=example.org;
 dmarc=fail (p=none sp=none pct=100) action=none header.from=example.org;
 dkim=none (message not signed); arc=pass (0 oda=0 ltdi=1)
Authentication-Results: spf=fail (sender IP is 100.24.129.5)
 smtp.mailfrom=example.org; dkim=none (message not signed)
 header.d=none;dmarc=fail action=none header.from=example.org;compauth=pass reason=130
Received: from ipw.inkyphishfence.com (100.24.129.5) by
 MN0PEPF00000001.mail.protection.outlook.com (10.167.1.1) with Microsoft SMTP
 Server (version=TLS1_3, cipher=TLS_AES_256_GCM_SHA384) id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:34 +0000
Received: from BL0PR01CU001.outbound.protection.outlook.com (mail-xx2.outbound.protection.outlook.com [40.93.0.10])
 by ipw.inkyphishfence.com (Postfix) with ESMTPS id 4Dq1Zz2abc
 for <sam.lee@contoso.example>; Tue, 1 Dec 2026 15:00:32 +0000 (UTC)
ARC-Seal: i=2; a=rsa-sha256; s=arcselector10001; d=microsoft.com; cv=pass; b=abc=
ARC-Authentication-Results: i=2; mx.microsoft.com 1; spf=pass (sender ip is
 2a01:111:f403:c000::1) smtp.rcpttodomain=contoso.example smtp.mailfrom=example.org;
 dmarc=pass (p=none sp=none pct=100) action=none header.from=example.org;
 dkim=none (message not signed); arc=pass (0 oda=0 ltdi=1)
Received: from BLAP01CA0001.prod.outlook.com (2603:10b6:1:2::19) by
 PH0PR01MB0001.prod.outlook.com (2603:10b6:510:1::1) with Microsoft SMTP
 Server id 15.20.1; Tue, 1 Dec 2026 15:00:23 +0000
Received: from SA0PR01CU001.outbound.protection.outlook.com
 (2a01:111:f403:c000::1) by BL0PEPF00000001.mail.protection.outlook.com
 (2603:10b6:1:4::1) with Microsoft SMTP Server (version=TLS1_3,
 cipher=TLS_AES_256_GCM_SHA384) id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:22 +0000
ARC-Seal: i=1; a=rsa-sha256; s=arcselector10001; d=microsoft.com; cv=none; b=abc=
ARC-Authentication-Results: i=1; mx.microsoft.com 1; spf=fail (sender ip is
 198.51.100.94) smtp.rcpttodomain=contoso.example smtp.mailfrom=example.org;
 dmarc=fail (p=none sp=none pct=100) action=none header.from=example.org;
 dkim=none (message not signed); arc=none (0)
Received: from PH8PR01CA0001.prod.outlook.com (2603:10b6:1:3::22) by
 LV8PR01MB0001.prod.outlook.com (2603:10b6:408:1::1) with Microsoft SMTP
 Server id 15.20.1; Tue, 1 Dec 2026 15:00:15 +0000
Received: from [127.0.0.1] (198.51.100.94) by
 PH0PEPF00000001.mail.protection.outlook.com (10.167.1.2) with Microsoft SMTP
 Server (version=TLS1_3, cipher=TLS_AES_256_GCM_SHA384) id 15.20.1 via Frontend Transport; Tue, 1 Dec 2026 15:00:14 +0000
Content-Type: multipart/alternative; boundary=""--_NmP-0123456789abcdef-Part_1""
From: Alex <alex@example.org>
To: ""Sam Lee"" <sam.lee@contoso.example>
Subject: Bid for Sam Lee
Message-ID: <0a1b2c3d-1111-2222-3333-444455556666@example.org>
Date: Tue, 1 Dec 2026 15:00:13 +0000
MIME-Version: 1.0
Return-Path: bounce+sam.lee=contoso.example@example.org
X-MS-Exchange-CrossTenant-Id: aaaabbbb-1111-2222-3333-ccccddddeeee
X-MS-Exchange-CrossTenant-OriginalAttributedTenantConnectingIp: TenantId=aaaabbbb-1111-2222-3333-ccccddddeeee;Helo=[contoso-example.mail.protection.outlook.com]
X-Forefront-Antispam-Report: CIP:100.24.129.5;CTRY:US;SCL:-1;SFV:SKN;H:ipw.inkyphishfence.com;CAT:NONE;DIR:INB;";

    [STAThread]
    static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "live") { TestLive(); return; }
        Console.WriteLine("Good emails");
        var check = SenderCheck.Run(Gmail);
        Is("Newsletter through a mailing service passes", check.Verdict == Level.Pass);
        Is("Uses the matching DKIM signature", Level.Pass == Find(check, "DKIM").Level && Find(check, "DKIM").Meaning.Contains("Signed by example.com"));
        Is("SPF for another domain is only information", Find(check, "SPF").Level == Level.Info);
        Is("Reads coded names and subjects", check.FromText == "Café Example <news@example.com>" && check.Subject == "Your December newsletter");
        Is("Route has 3 stops, oldest first", check.Hops.Count == 3 && check.Hops[0].FromIp == "10.2.3.4" && check.Hops[1].Delay == TimeSpan.FromSeconds(2));
        Is("Names the sending server", Find(check, "Likely true source").Result == "out1.mailer.example.net [198.51.100.7]");
        Is("Sees encryption", check.Hops[1].Encrypted && !check.Hops[0].Encrypted);
        Is("Forwarded mail with a valid signature still passes", SenderCheck.Run(Gmail.Replace("spf=pass (google", "spf=softfail (google")).Verdict == Level.Pass);

        Console.WriteLine("Bad emails");
        check = SenderCheck.Run(Microsoft365);
        Is("Forged bank email fails", check.Verdict == Level.Fail);
        Is("Microsoft 365 is recognized as the checker", Find(check, "Who ran the checks") == null);
        Is("DMARC and SPF fail", Find(check, "DMARC").Level == Level.Fail && Find(check, "SPF").Level == Level.Fail);
        Is("Phishing mark is read", Find(check, "Microsoft 365 filter").Meaning.Contains("phishing"));
        Is("Different reply address is pointed out", Find(check, "Reply-To").Level == Level.Warn);
        Is("Old date is pointed out", Find(check, "Date").Level == Level.Warn);
        Is("Sending server is the outside one", Find(check, "Likely true source").Result.Contains("203.0.113.66"));
        Is("Outside server claiming to be Microsoft is still found", Find(SenderCheck.Run(Microsoft365.Replace("from vps.example.net (", "from mail.outlook.com (")), "Likely true source").Result.Contains("203.0.113.66"));
        Is("Name showing another address fails", SenderCheck.Run(Gmail.Replace("=?UTF-8?Q?Caf=C3=A9_Example?=", "\"ceo@example.org\"")).Verdict == Level.Fail);
        Is("Two From headers fail", SenderCheck.Run(Gmail + "\nFrom: boss@example.org").Verdict == Level.Fail);
        Is("Check for a different From address fails", SenderCheck.Run(Gmail.Replace("header.from=example.com", "header.from=example.org")).Verdict == Level.Fail);
        Is("Lookalike letters are pointed out", SenderCheck.Run(Gmail.Replace("news@example.com", "news@xn--exmple-cua.com")).Findings.Any(f => f.Result == "Uses special letters"));
        Is("Hidden text direction is pointed out", SenderCheck.Run(Gmail.Replace("From: ", "From: \u202Eabc ")).Findings.Any(f => f.Result == "Has hidden characters"));
        Is("Microsoft overruling DMARC is a warning", Find(SenderCheck.Run(Microsoft365.Replace("compauth=fail reason=000", "compauth=none reason=905")), "DMARC").Level == Level.Warn);

        Console.WriteLine("Fake results added by a sender");
        var stripped = Gmail.Substring(0, Gmail.IndexOf("Authentication-Results: mx")) + Gmail.Substring(Gmail.IndexOf("Received: from app-7"));
        Is("No results is a warning, not a pass", SenderCheck.Run(stripped).Verdict == Level.Warn);
        var fake = "Authentication-Results: mx.google.com; spf=pass smtp.mailfrom=example.com; dkim=pass header.d=example.com; dmarc=pass header.from=example.com\n";
        Is("Fake results low in the list don't pass", SenderCheck.Run(stripped + "\n" + fake).Verdict == Level.Warn);
        Is("Results from an unknown server don't pass", SenderCheck.Run(Gmail.Replace("Authentication-Results: mx.google.com", "Authentication-Results: mx.example.org")).Verdict == Level.Warn);
        Is("Fake pass below a real fail is ignored", SenderCheck.Run(Gmail.Replace("dmarc=pass", "dmarc=fail") + "\n" + fake).Verdict == Level.Fail);
        Is("Headers written in the message body are ignored", SenderCheck.Run(stripped + "\n\n" + fake).Findings.Any(f => f.Result == "No results found"));

        Console.WriteLine("Emails passed on by Inky");
        check = SenderCheck.Run(Inky);
        Is("Confirmed ARC results pass", check.Verdict == Level.Pass && Find(check, "ARC").Level == Level.Pass && Find(check, "DMARC").Level == Level.Pass && Find(check, "SPF").Level == Level.Pass);
        Is("The final check on Inky's server is only information", Find(check, "Final check").Level == Level.Info && Find(check, "Final check").Result == "spf=fail, dkim=fail, dmarc=fail");
        Is("Names the original sending server, not Inky's", Find(check, "Likely true source").Result.Contains("198.51.100.9") && Find(check, "Mail filter").Result == "Inky");
        var broken = Inky.Replace("cv=pass", "cv=fail").Replace("arc=pass (0", "arc=fail (0");
        check = SenderCheck.Run(broken);
        Is("Unconfirmed ARC results are a warning, not a pass", check.Verdict == Level.Warn && Find(check, "ARC").Level == Level.Warn && Find(check, "DMARC").Level == Level.Info);
        var forged = Inky.Replace("dmarc=pass", "dmarc=fail").Replace("spf=pass (sender", "spf=fail (sender");
        Is("A sender that failed before Inky still fails", SenderCheck.Run(forged).Verdict == Level.Fail && SenderCheck.Run(forged.Replace("arc=pass (0", "arc=fail (0")).Verdict == Level.Fail);
        var inkySeal = "ARC-Seal: i=2; d=inkyphishfence.com; cv=pass; b=a\nARC-Authentication-Results: i=2; ipw.inkyphishfence.com; spf=softfail smtp.mailfrom=example.org; dmarc=fail header.from=example.org\n";
        var threeSets = Inky.Replace("i=2;", "i=3;").Replace("Received: from CH0PR", inkySeal + "Received: from CH0PR");
        Is("Looks past Inky's own seal", SenderCheck.Run(threeSets).Verdict == Level.Pass);
        Is("An unknown sealer in the chain is a warning", SenderCheck.Run(threeSets.Replace("d=inkyphishfence.com", "d=example.net")).Verdict != Level.Pass);
        var noArc = string.Join("\n", EmailHeaders.Parse(Inky).All.Where(h => !h.Name.StartsWith("ARC-")).Select(h => h.Name + ": " + h.Raw));
        Is("No ARC results is a warning", SenderCheck.Run(noArc).Verdict == Level.Warn && Find(SenderCheck.Run(noArc), "ARC").Result == "Not found");
        Is("A server only claiming to be Inky still fails", SenderCheck.Run(noArc.Replace("100.24.129.5", "203.0.113.66")).Verdict == Level.Fail);
        var fakeSet = "ARC-Seal: i=9; d=microsoft.com; cv=pass; b=a\nARC-Authentication-Results: i=9; mx.microsoft.com 1; dmarc=pass header.from=example.org; arc=pass\n";
        Is("Fake ARC results from a sender don't pass", SenderCheck.Run(Microsoft365 + "\n" + fakeSet).Verdict == Level.Fail && SenderCheck.Run(noArc + "\n" + fakeSet).Verdict != Level.Pass);
        Is("Two sets with the same number don't pass", SenderCheck.Run(Inky + "\n" + fakeSet.Replace("i=9", "i=1")).Verdict != Level.Pass);
        var chain = threeSets.Replace("d=inkyphishfence.com", "d=example.net");
        Is("A sealer hidden behind filler breaks the chain", SenderCheck.Run(chain.Replace("ARC-Seal: i=2;", "ARC-Seal: z=" + new string('a', 9000) + "; i=2;")).Verdict != Level.Pass);
        Is("A missing set breaks the chain", SenderCheck.Run(Inky.Replace("i=2;", "i=3;")).Verdict != Level.Pass);
        Is("A repeated set breaks the chain", SenderCheck.Run(threeSets.Replace(inkySeal, inkySeal + inkySeal)).Verdict != Level.Pass);
        var resent = Inky.Replace("100.24.129.5", "203.0.113.66");
        check = SenderCheck.Run(resent);
        Is("A changed email sent on from a trusted mail service doesn't pass", check.Verdict == Level.Fail && Find(check, "ARC").Level == Level.Warn && !check.Findings.Any(f => f.Level == Level.Pass));
        check = SenderCheck.Run(resent.Replace("compauth=fail reason=001", "compauth=none"));
        Is("Forwarded mail that only passed earlier is a warning", check.Verdict == Level.Warn && Find(check, "ARC").Result == "Passed earlier only");
        var elsewhere = Inky.Replace("198.51.100.9) smtp.rcpttodomain=example.com", "198.51.100.9) smtp.rcpttodomain=other.example");
        Is("Results saved for another mailbox don't pass through Inky", elsewhere != Inky && SenderCheck.Run(elsewhere).Verdict == Level.Warn && Find(SenderCheck.Run(elsewhere), "ARC").Result == "From another mailbox");
        Is("Results saved at another provider don't pass through Inky", SenderCheck.Run(Inky.Replace("ARC-Seal: i=1; a=rsa-sha256; s=arcselector10001; d=microsoft.com", "ARC-Seal: i=1; a=rsa-sha256; d=google.com")).Verdict == Level.Warn);
        System.Func<string, string, string> stop = (from, by) => "Received: from " + from + " by " + by + " with ESMTPS id 1; Tue, 1 Dec 2026 15:00:05 +0000\n";
        const string fail = "spf=fail smtp.mailfrom=example.org; dmarc=fail header.from=example.org", pass = "spf=pass (google.com: domain of a@example.org designates 40.93.0.10 as permitted sender) smtp.mailfrom=a@example.org; dmarc=pass header.from=example.org";
        System.Func<string, SenderCheck> workspace = first => SenderCheck.Run("ARC-Seal: i=3; d=google.com; cv=pass; b=a\nARC-Authentication-Results: i=3; mx.google.com; arc=pass; " + fail + "\n" + stop("ipw.inkyphishfence.com (ipw.inkyphishfence.com. [100.24.129.5])", "mx.google.com") + "Authentication-Results: mx.google.com; arc=pass; " + fail + "\n"
            + stop("mail-a.google.com (mail-a.google.com [209.85.128.1])", "ipw.inkyphishfence.com")
            + "ARC-Seal: i=2; d=google.com; cv=pass; b=a\nARC-Authentication-Results: i=2; mx.google.com; " + pass + "\n" + stop("relay.outbound.protection.outlook.com (relay.outbound.protection.outlook.com. [40.93.0.10])", "mx.google.com")
            + "ARC-Seal: i=1; d=microsoft.com; cv=none; b=a\nARC-Authentication-Results: i=1; mx.microsoft.com 1; " + first + "\n" + stop("host.example.net (198.51.100.94)", "A.mail.protection.outlook.com (10.1.1.1)")
            + "From: Alex <alex@example.org>\nTo: sam@corp.example\nSubject: Hi\nDate: Tue, 1 Dec 2026 15:00:00 +0000\nMessage-ID: <1@example.org>");
        check = workspace(fail.Replace("spf=fail", "spf=fail (sender ip is 198.51.100.94)"));
        Is("A relay's pass is caught at Google with Inky too", check.Verdict == Level.Fail && Find(check, "First server").Result == "Failed, then passed" && check.Hops.Single(h => h.IsOrigin).FromIp == "198.51.100.94");
        Is("And the same route passes when the first server did", workspace("spf=pass (sender ip is 198.51.100.94) smtp.mailfrom=example.org; dmarc=pass header.from=example.org").Verdict == Level.Pass);
        foreach (var older in new[] { "", stop("fake.example.com (192.0.2.50)", "Y.mail.protection.outlook.com (10.1.1.1)") })
        {
            check = SenderCheck.Run(stop("ipw.inkyphishfence.com (100.24.129.5)", "X.mail.protection.outlook.com (10.1.1.1)") + stop("mail.example.net (mail.example.net [203.0.113.66])", "ipw.inkyphishfence.com") + older + "From: Alex <alex@example.org>\nDate: Tue, 1 Dec 2026 15:00:00 +0000");
            Is("Names the outside server when Inky gets the email first", check.Verdict != Level.Pass && check.Hops.Single(h => h.IsOrigin).FromIp == "203.0.113.66");
        }
        Is("SMTPSVC doesn't mean encrypted", !SenderCheck.Run("Received: from a.example.net (198.51.100.7) by b.example.com with Microsoft SMTPSVC(10.0.17763.1); Tue, 1 Dec 2026 15:00:05 +0000\nFrom: a@example.net").Hops[0].Encrypted);
        Is("A saved signature isn't called unchanged", Find(SenderCheck.Run(Inky), "DKIM").Meaning.Contains("before that check"));
        Is("ARC results about another address don't pass", SenderCheck.Run(Inky.Replace("sam@example.org", "sam@example.net")).Verdict == Level.Fail);

        Console.WriteLine("Messy or wrong input");
        Is("Empty text gives no result", SenderCheck.Run("") == null && SenderCheck.Run(null) == null && SenderCheck.Run(" \r\n\r\n ") == null);
        Is("Ordinary writing gives no result", SenderCheck.Run("Hi Sam, see you at lunch.\nThanks") == null);
        Is("Lost line indents still work", SenderCheck.Run(string.Join("\n", Gmail.Split('\n').Select(l => l.Trim()))).Verdict == Level.Pass);
        Is("An empty line after every line still works", SenderCheck.Run(Gmail.Replace("\r", "").Replace("\n", "\n\n")).Verdict == Level.Pass);
        var whole = Gmail.Replace("\r", "") + "\n\nHi Sam,\n\nFrom: Alex <alex@example.net>\nSent: Monday";
        foreach (var gap in new[] { "    ", "\t", "" })
            Is("An indented email's message isn't read as headers", SenderCheck.Run(string.Join("\n", whole.Split('\n').Select(l => l == "" ? gap : (gap == "" ? "  " : gap) + l))).Verdict == Level.Pass);
        Is("An indented paste with an empty line after every line works", SenderCheck.Run(string.Join("\n  \n", Gmail.Replace("\r", "").Split('\n').Select(l => "  " + l))).Verdict == Level.Pass);
        foreach (var sample in new[] { Microsoft365, Relayed })
        {
            var spaced = SenderCheck.Run(sample.Replace("\r", "").Replace("\n", "\n\n"));
            var bare = SenderCheck.Run(string.Join("\n\n", sample.Replace("\r", "").Split('\n').Select(l => l.Trim())));
            var plain = SenderCheck.Run(sample);
            Is("It works when the first header is a long one too", spaced.Verdict == plain.Verdict && spaced.FromText == plain.FromText && spaced.Hops.Count == plain.Hops.Count);
            Is("And when copying lost the spaces as well", bare.FromText == plain.FromText && bare.Hops.Count == plain.Hops.Count);
        }
        Is("Only a From line is a warning", SenderCheck.Run("From: sam@example.com").Verdict == Level.Warn);
        Is("Broken values don't crash", SenderCheck.Run("From: <<\"((\nDate: 99 Dec 2026 99:99 +9999\nReceived: ;;;\nReceived: from\nAuthentication-Results: ;=;dmarc=\nSubject: =?bad?B?!!?=\nReply-To: @") != null);
        var timer = Stopwatch.StartNew();
        SenderCheck.Run("From: " + new string('(', 900000) + "\nReceived: from " + new string('a', 900000) + "\nAuthentication-Results: " + new string('=', 900000));
        Is("A giant fake header doesn't freeze it (" + timer.ElapsedMilliseconds + " ms)", timer.ElapsedMilliseconds < 5000);

        Console.WriteLine("Small parts");
        Is("Finds the registered domain", DomainList.GetOwner("mail.shop.example.co.uk") == "example.co.uk" && DomainList.GetOwner("a.b.example.com") == "example.com" && DomainList.GetOwner("www.city.kobe.jp") == "city.kobe.jp" && DomainList.GetOwner("x.y.foo.ck") == "y.foo.ck");
        Is("Two shops on one country ending are different", !DomainList.SameOwner("one.co.uk", "two.co.uk"));
        Is("Reads a list of addresses", string.Join("|", HeaderText.ReadAddresses("\"Lee, Sam\" <sam@example.com>, Team: a@example.org (work), <b@example.net>;").Select(a => a.Name + "=" + a.Address)) == "Lee, Sam=sam@example.com|=a@example.org|=b@example.net");
        Is("Reads time zones", HeaderText.ReadDate("Tue, 1 Dec 2026 09:00:00 EST") == new DateTimeOffset(2026, 12, 1, 14, 0, 0, TimeSpan.Zero));
        Is("Knows private addresses", !MailRoute.IsPublic("10.1.2.3") && !MailRoute.IsPublic("172.20.0.1") && !MailRoute.IsPublic("fe80::1") && MailRoute.IsPublic("8.8.8.8") && MailRoute.IsPublic("2607:f8b0::1"));

        Console.WriteLine("Path and IP lookups");
        check = SenderCheck.Run(Inky);
        Is("Marks one original sending server", check.Hops.Count(h => h.IsOrigin) == 1 && check.Hops.Single(h => h.IsOrigin).FromIp == "198.51.100.9");
        Is("Says what each stop did", string.Join("|", check.Hops.Select(h => h.Role)) == "Likely true source|Handed to Inky by a Microsoft 365 relay, shared, don't block|Inky passed it back. Your filter, don't block|Inside the mail provider");
        Is("Stops before the first real one are only claims", SenderCheck.Run(Gmail).Hops[0].Role.StartsWith("Claimed"));
        Is("Lists each address once", check.FindAddresses().Distinct().Count() == check.FindAddresses().Count && check.FindAddresses().Contains("100.24.129.5"));
        var known = new System.Collections.Generic.Dictionary<string, IpInfo>();
        foreach (var ip in check.FindAddresses()) { known[ip] = new IpInfo { Ip = ip }; new IpLookup(Answer).Look(known[ip], ip == "198.51.100.9", () => { }, CancellationToken.None).Wait(); }
        var info = known["198.51.100.9"];
        Is("Reads location, owner and network", info.Location == "Falkenstein, Germany" && info.Owner == "Example Hosting GmbH" && info.Network == "AS64500 EXAMPLE-AS" && info.Range.StartsWith("198.51.100.0/24") && info.Since == "2010-02-03" && info.Failed.Count == 0);
        Is("Reads the American registry's names too", known["100.24.129.5"].Owner == "Example Cloud Inc. (EXC)" && known["100.24.129.5"].Range == "100.24.0.0/13 (EXC-NET)");
        Is("Reads server name and abuse contact", info.ServerName == "static.example.net" && info.Abuse == "abuse@example.net");
        Is("A blocklist that failed is not shown as clean", info.ListsChecked == 2 && info.ListsFailed == 1 && MailRoute.DescribeBlocklists(info).Contains("1 could not be checked"));
        check.AddLookups(known);
        Is("A listed sender is a warning", check.Verdict == Level.Warn && Find(check, "Blocklists").Meaning.Contains("Example List"));
        Is("Shows where it was sent from and the countries", Find(check, "Sent from").Result == "Falkenstein, Germany" && Find(check, "Countries on the way").Result.StartsWith("Germany > United States"));
        var nameless = new IpInfo { Ip = "198.51.100.9" };
        new IpLookup((a, s) => a.Contains("reverse") ? Task.FromResult("{\"status\":\"ok\",\"data\":{\"result\":null}}") : Answer(a, s)).Look(nameless, false, () => { }, CancellationToken.None).Wait();
        var unnamed = new System.Collections.Generic.Dictionary<string, IpInfo> { { nameless.Ip, nameless } };
        Is("A server without a name isn't called \"none\"", nameless.NameOrNone == "none" && !check.DescribeSource(unnamed).Contains("none") && check.DescribeSource(unnamed).Contains("mail.example.org"));
        check.AddLookups(known);
        Is("Looking up twice doesn't repeat rows", check.Findings.Count(f => f.Check == "Sent from") == 1);
        var withIps = Report.Build(check, "Test", true, true, true, false, false, known);
        Is("Report includes the IP details", withIps.Contains("Owner: Example Hosting GmbH") && withIps.Contains("RIPEstat"));
        Is("The key inside a failed blocklist answer never shows", !withIps.Contains("SECRETKEY"));
        var down = new IpInfo { Ip = "198.51.100.9" };
        new IpLookup((a, s) => { throw new HttpRequestException(); }).Look(down, false, () => { }, CancellationToken.None).Wait();
        Is("No internet is reported, not hidden", down.Failed.Count == 5);
        var junk = new IpInfo { Ip = "198.51.100.9" };
        foreach (var bad in new[] { "", "null", "[]", "<html>", "{\"status\":\"ok\",\"data\":{\"records\":[1,null,[2]],\"asns\":7,\"located_resources\":[null,\"x\"],\"result\":5}}" })
            new IpLookup((a, s) => Task.FromResult(bad)).Look(junk, false, () => { }, CancellationToken.None).Wait();
        Is("Broken answers don't crash", junk.Location == "");
        int asked = 0;
        new IpLookup((a, s) => { asked++; return Task.FromResult(""); }).Look(new IpInfo { Ip = "10.1.2.3" }, true, () => { }, CancellationToken.None).Wait();
        Is("Private addresses are never sent", asked == 0);

        Console.WriteLine("Emails relayed through Microsoft 365 (new in 1.4)");
        check = SenderCheck.Run(Relayed);
        Is("Shows the recorded address, not the claimed one", check.Hops[0].FromIp == "198.51.100.94" && check.Hops[0].ClaimedIp == "127.0.0.1" && Find(check, "Server greeting").Level == Level.Warn);
        Is("Finds the true source behind the relay and Inky", check.Hops.Single(h => h.IsOrigin) == check.Hops[0] && check.DescribeSource(new System.Collections.Generic.Dictionary<string, IpInfo>()).StartsWith("198.51.100.94"));
        Is("Fail, pass, fail at the right stops", Find(check, "Checks at each step")?.Result == "stop 1 fail, stop 3 pass, stop 6 fail");
        Is("The relay's pass doesn't make the email pass", check.Verdict == Level.Fail && Find(check, "First server").Result == "Failed, then passed");
        Is("Explains it in plain words", check.Why == "Started at a server not allowed to send for example.org, then passed after a Microsoft 365 relay.");
        Is("Names the relays and says not to block them", string.Join("|", check.Hops.Select(h => h.Role)) == "Likely true source|Inside Microsoft 365|Microsoft 365 relay, shared, don't block|Inside Microsoft 365|Handed to Inky by a Microsoft 365 relay, shared, don't block|Inky passed it back. Your filter, don't block|Inside the mail provider|Inside the mail provider");
        Is("The relay's pass is not shown as good", check.JudgeStep(check.Hops[0]) == Level.Fail && check.JudgeStep(check.Hops[2]) == Level.Warn && check.JudgeStep(check.Hops[5]) == Level.Info);
        Is("No row says the sender is real", Find(check, "DMARC").Level == Level.Info && Find(check, "DMARC").Meaning.Contains("doesn't prove") && Find(check, "SPF").Level == Level.Info && !check.Findings.Any(f => f.Meaning.Contains("really came from")));
        Is("Script signs are pointed out", Find(check, "Sent by a script").Result == "Nodemailer's _NmP boundary, [127.0.0.1] greeting" && Find(check, "Sent by a script").Level == Level.Warn);
        var unseen = string.Join("\n", EmailHeaders.Parse(Relayed).All.Where(h => !h.Start.Contains("i=1;")).Select(h => h.Name + ": " + h.Raw));
        Is("A first server nobody checked is a warning", SenderCheck.Run(unseen).Verdict == Level.Warn && Find(SenderCheck.Run(unseen), "First server").Result == "Never checked");
        Is("Why names what caused the fail", SenderCheck.Run(unseen.Replace("From: Alex <", "From: \"ceo@bank.example\" <")).Why.StartsWith("Sender name"));
        var vouched = SenderCheck.Run(unseen + "\nAuthentication-Results: spf=pass (sender IP is 198.51.100.94) smtp.mailfrom=example.org; dmarc=pass header.from=example.org");
        Is("An unconfirmed pass for the first server doesn't count", vouched.Verdict == Level.Warn && Find(vouched, "First server").Result == "Not confirmed" && Find(vouched, "DMARC").Level == Level.Info);
        Is("A first server that passed is not a problem", Find(SenderCheck.Run(Relayed.Replace("spf=fail (sender ip is\r\n 198", "spf=fail (sender ip is\n 198").Replace("dmarc=fail (p=none", "dmarc=pass (p=none")), "First server") == null);
        var pretend = Relayed.Replace("2a01:111:f403:c000::1", "2001:db8:1::1");
        Is("A server only calling itself Microsoft is not a relay", SenderCheck.Run(pretend).Hops.Single(h => h.IsOrigin).FromIp == "2001:db8:1::1");
        var direct = Relayed.Substring(Relayed.IndexOf("Received: from SA0PR"));
        Is("Works without Inky too", SenderCheck.Run(direct + "\nX-Forefront-Antispam-Report: CIP:2a01:111:f403:c000::1;").Hops.Single(h => h.IsOrigin).FromIp == "198.51.100.94");
        var mailbox = Relayed.Replace("with Microsoft SMTP\r\n Server id 15.20.1; Tue, 1 Dec 2026 15:00:15", "with mapi id 15.20.1; Tue, 1 Dec 2026 15:00:15").Replace("with Microsoft SMTP\n Server id 15.20.1; Tue, 1 Dec 2026 15:00:15", "with mapi id 15.20.1; Tue, 1 Dec 2026 15:00:15");
        check = SenderCheck.Run(mailbox);
        Is("Stops made up below a Microsoft mailbox are only claims", check.Hops.Single(h => h.IsOrigin).FromIp == "2a01:111:f403:c000::1" && check.Hops[0].Role.StartsWith("Claimed") && check.DescribeSource(new System.Collections.Generic.Dictionary<string, IpInfo>()).Contains("Don't block"));
        var colleague = Inky.Replace("from mail.example.org (198.51.100.9)", "from CH0PR01MB0001.prod.outlook.com (2603:10b6:408:1::5)");
        Is("A colleague's email names no outside source", SenderCheck.Run(colleague).Hops.All(h => !h.IsOrigin));
        var inside = string.Join("\n", EmailHeaders.Parse(colleague).All.Where(h => !h.Start.Contains("inkyphishfence") && !h.Name.StartsWith("ARC-") && !h.Name.StartsWith("X-Forefront")).Select(h => h.Name + ": " + h.Raw));
        check = SenderCheck.Run(inside);
        Is("A colleague's email without Inky names no outside source either", check.Hops.Count > 0 && check.Hops.All(h => !h.IsOrigin) && Find(check, "Likely true source").Result == "Not shown");
        foreach (var line in new[] { "from [127.0.0.1] (unknown [198.51.100.94])", "from [127.0.0.1] (static.example.net. [198.51.100.94])", "from unknown (HELO [127.0.0.1]) (198.51.100.94)", "from [198.51.100.94] (port=5000 helo=[127.0.0.1])", "from static.example.net ([198.51.100.94] helo=[127.0.0.1])", "from [127.0.0.1] ([198.51.100.94])" })
        {
            var hop = SenderCheck.Run("Received: " + line + " by mx.example.com with ESMTPS id 1; Tue, 1 Dec 2026 15:00:14 +0000").Hops[0];
            Is("Reads both addresses in \"" + line + "\"", hop.FromIp == "198.51.100.94" && hop.ClaimedIp == "127.0.0.1" && hop.Mismatch);
        }
        var same = SenderCheck.Run("Received: from [198.51.100.94] (host.example.net [198.51.100.94]) by mx.example.com with ESMTPS id 1; Tue, 1 Dec 2026 15:00:14 +0000").Hops[0];
        Is("Matching addresses are not flagged", same.FromIp == "198.51.100.94" && !same.Mismatch);
        Is("A mail app that signed in is not a warning", Find(SenderCheck.Run("Received: from [192.168.1.5] (host.example.net [198.51.100.94]) by mx.example.com with ESMTPSA id 1; Tue, 1 Dec 2026 15:00:14 +0000\nFrom: a@example.com"), "Server greeting").Level == Level.Info);
        Is("Knows address ranges", MailRoute.InRanges("40.93.0.10", CheckSettings.MicrosoftRelays) && !MailRoute.InRanges("40.94.0.1", CheckSettings.MicrosoftRelays) && MailRoute.InRanges("2a01:111:f403:c000::1", CheckSettings.MicrosoftRelays) && !MailRoute.InRanges("2a01:112::1", CheckSettings.MicrosoftRelays));

        Console.WriteLine("Fakes and mail providers (new in 1.5)");
        const string body = "\nFrom: Bank <billing@example.com>\nTo: sam@corp.example\nSubject: Hello\nDate: Tue, 1 Dec 2026 15:00:00 +0000\nMessage-ID: <1@example.com>";
        const string sureFake = "\nAuthentication-Results: mx.corp.example; spf=pass smtp.mailfrom=example.com; dkim=pass header.d=example.com; dmarc=pass header.from=example.com";
        const string arrived = " by mx.corp.example with ESMTPS id 1; Tue, 1 Dec 2026 15:00:05 +0000";
        const string invented = "\nReceived: from good.example.com (good.example.com [198.51.100.7])" + arrived;
        foreach (var line in new[] { "from mx.corp.example (unknown [203.0.113.66])", "from mx.corp.example ([203.0.113.66])", "from mx.corp.example (mx.corp.example [203.0.113.66] (may be forged))" })
        {
            check = SenderCheck.Run("Received: " + line + arrived + sureFake + invented + body);
            Is("A stranger using the provider's name doesn't pass: " + line, check.Verdict != Level.Pass && check.Hops.Single(h => h.IsOrigin).FromIp == "203.0.113.66");
        }
        foreach (var name in new[] { "by", "with", "id", "via", "for", "from", "(", ")", "((", "by;", "(mx.corp.example" })
            foreach (var rest in new[] { " (unknown [203.0.113.66])", " ([203.0.113.66])" })
            {
                check = SenderCheck.Run("Received: from " + name + rest + arrived + sureFake + invented + body);
                Is("A server calling itself \"" + name + "\" is still a stranger:" + rest, check.Verdict != Level.Pass && check.Hops.Single(h => h.IsOrigin).FromIp == "203.0.113.66" && check.Hops.Last().By == "mx.corp.example");
            }
        foreach (var line in new[] { "from unknown (HELO (10.0.0.1)) (203.0.113.66)", "from unknown (HELO a(10.0.0.1)) (203.0.113.66)", "from unknown (HELO 10.0.0.1)(203.0.113.66)", "from host.example.net ([203.0.113.66] helo=a(10.0.0.1)", "from 203.0.113.66 (EHLO )[10.0.0.1];)" })
            Is("A made-up address in a greeting isn't believed: " + line, SenderCheck.Run("Received: " + line + arrived + sureFake + invented + body).Verdict != Level.Pass);
        var stranger = "Received: from host.example.net (host.example.net [203.0.113.66])" + arrived;
        check = SenderCheck.Run(stranger + sureFake + body);
        Is("A computer named under the provider's own domain is still a stranger", SenderCheck.Run("Received: from pc7.dorm.corp.example (pc7.dorm.corp.example [203.0.113.66])" + arrived + sureFake + invented + body).Verdict != Level.Pass);
        Is("Tabs in an email can't start a new cell in the report", !Report.Build(SenderCheck.Run(stranger + body.Replace("Date: ", "Date: x\t=HYPERLINK(1)")), "Test", true, true, true, true, false, new System.Collections.Generic.Dictionary<string, IpInfo>()).Contains("\t"));
        Is("Fake results from a sender don't pass when the provider adds none", check.Verdict == Level.Warn && Find(check, "Who ran the checks").Meaning.Contains("below") && Find(check, "DMARC").Level == Level.Info);
        Is("Results above the provider's stop still pass", SenderCheck.Run(sureFake.Trim() + "\n" + stranger + body).Verdict == Level.Pass);
        var google = "Received: from host.example.net (host.example.net. [203.0.113.66]) by mx.google.com with ESMTPS id 1; Tue, 1 Dec 2026 15:00:05 +0000\nAuthentication-Results: mx.google.com; spf=neutral smtp.mailfrom=example.com";
        Is("A fake second result can't fill in what Gmail left out", SenderCheck.Run(google + sureFake.Replace("mx.corp.example", "mx.google.com") + body).Verdict == Level.Warn);
        Is("Gmail results still pass when the sender adds no stops", SenderCheck.Run(google.Replace("spf=neutral", "spf=pass") + body).Verdict == Level.Pass);

        System.Func<string, Level> at = results => SenderCheck.Run("Authentication-Results: mx.corp.example; " + results + "\n" + stranger + body).Verdict;
        Is("A fake pass inside a quoted bounce address doesn't count", at("spf=pass smtp.mailfrom=\"a\\\";dmarc=pass header.from=example.com;b=\\\"\"@evil.example; dmarc=fail header.from=example.com") == Level.Fail);
        Is("A fake pass inside a comment doesn't count", at("spf=pass (sender a\\);dmarc=pass header.from=example.com;b=(\\)) smtp.mailfrom=evil.example; dmarc=none header.from=example.com") == Level.Warn);
        Is("Of two DMARC results the worst counts", at("spf=none; dmarc=pass header.from=example.com; dmarc=fail header.from=example.com") == Level.Fail && at("spf=none; dmarc=pass header.from=example.com; dmarc=none header.from=example.com") == Level.Warn);
        foreach (var trick in new[] { ");dmarc=pass", ");dkim=pass header.d=example.com", ";dmarc=pass)smtp.mailfrom=<;", ")header.from=example.com;dmarc=pass<" })
            Is("A quoted address in a comment can't add a pass: " + trick, at("spf=pass (domain of \"" + trick + "\"@evil.example names 203.0.113.66) smtp.mailfrom=\"" + trick + "\"@evil.example; dmarc=none header.from=example.com") == Level.Warn);
        Is("A quoted bounce address belongs to the domain after the quotes", at("spf=pass smtp.mailfrom=\"a@example.com\"@evil.example") == Level.Warn);
        Is("A bounce domain written inside a comment doesn't count", at("spf=pass (domain of \"(x) smtp.mailfrom=a@example.com \"@evil.example) smtp.mailfrom=evil.example") == Level.Warn);
        foreach (var claim in new[] { "dkim=pass header.d=example.com", "spf=fail smtp.mailfrom=evil.example; dmarc=pass header.from=example.com", "spf=pass smtp.mailfrom=example.com; dkim=fail" })
        {
            check = SenderCheck.Run("Authentication-Results: unknown.example; " + claim + "\n" + stranger + body);
            Is("Results that aren't believed are never called proof: " + claim, check.Verdict == Level.Warn && !check.Findings.Any(f => f.Level == Level.Pass || f.Meaning.Contains("is proven") || f.Meaning.Contains("proves the same"))
                && check.Findings.Where(f => (f.Check == "SPF" || f.Check == "DKIM") && f.Result == "fail").All(f => f.Level == Level.Warn));
        }
        Is("A believed DKIM match still explains an SPF fail", at("spf=fail smtp.mailfrom=evil.example; dkim=pass header.d=example.com") == Level.Pass);
        foreach (var from in new[] { "<a@example.com> <>", "<>", "Bank <billing>" })
        {
            check = SenderCheck.Run("Authentication-Results: mx.corp.example; dmarc=pass header.from=example.com\n" + stranger + System.Text.RegularExpressions.Regex.Replace(body, "(?m)^From: .*$", "From: " + from));
            Is("A From line without a readable address never passes: " + from, check.Verdict != Level.Pass && !check.Findings.Any(f => f.Level == Level.Pass));
        }
        foreach (var bounce in new[] { "198.51.100.94@example.org", "x@198.51.100.94", "a=198.51.100.94=b@example.org", "bounce@example.org" })
        {
            check = SenderCheck.Run("Received: from BL0PR01CU001.outbound.protection.outlook.com (mail-xx2.outbound.protection.outlook.com. [40.93.0.10]) by mx.google.com with ESMTPS id 1; Tue, 1 Dec 2026 15:00:32 +0000\n"
                + "Authentication-Results: mx.google.com; spf=pass (google.com: domain of " + bounce + " designates 40.93.0.10 as permitted sender) smtp.mailfrom=" + bounce + "; dmarc=pass header.from=example.org\n"
                + "ARC-Seal: i=1; a=rsa-sha256; d=microsoft.com; cv=none; b=abc=\nARC-Authentication-Results: i=1; mx.microsoft.com 1; spf=fail (sender ip is 198.51.100.94) smtp.mailfrom=example.org; dmarc=fail action=none header.from=example.org; dkim=none\n"
                + "Received: from host.example.net (198.51.100.94) by MN0PEPF00000001.mail.protection.outlook.com (10.167.1.1) with Microsoft SMTP Server id 15.20.1; Tue, 1 Dec 2026 15:00:23 +0000\n"
                + "From: Alex <alex@example.org>\nTo: sam.lee@contoso.example\nSubject: Hi\nDate: Tue, 1 Dec 2026 15:00:20 +0000\nMessage-ID: <1@example.org>");
            Is("An IP address in the bounce address can't hide a failed first server: " + bounce, check.Verdict == Level.Fail && Find(check, "First server").Result == "Failed, then passed");
        }
        foreach (var claim in new[] { "spf=pass smtp.mailfrom=example.com; dmarc=bestguesspass header.from=example.com", "dkim=pass header.d=example.com; dmarc=none header.from=example.com", "spf=fail smtp.mailfrom=evil.example; dkim=pass header.d=example.com" })
        {
            check = SenderCheck.Run("Authentication-Results: mx.corp.example; " + claim + "\n" + stranger + body);
            Is("The delivery path agrees with a pass: " + claim, check.Verdict == Level.Pass && check.JudgeStep(check.Hops.Last()) == Level.Pass);
        }
        check = SenderCheck.Run("Authentication-Results: mx.corp.example; dmarc=pass header.from=example.com\n" + stranger + System.Text.RegularExpressions.Regex.Replace(body, "(?m)^Date: .*$", "Date: 2026-12-01T14:15:05Z"));
        Is("Why explains a date that can't be read", check.Why == "Date: The date is not written in the standard way.");
        System.Func<string, SenderCheck> free = from => SenderCheck.Run("Authentication-Results: mx.corp.example; dmarc=pass header.from=gmail.com\n" + stranger + System.Text.RegularExpressions.Regex.Replace(body, "(?m)^From: .*$", "From: " + from));
        check = free("\"alex.boss@gmail.com\" <someone123@gmail.com>");
        Is("A name showing another Gmail address is a warning", check.Verdict == Level.Warn && Find(check, "Sender name").Level == Level.Warn);
        Is("A name showing the same Gmail address is fine", free("\"Alex.Boss@gmail.com\" <alexboss+news@gmail.com>").Verdict == Level.Pass);
        check = free("Alex <alex.boss@gmail.com>\nReply-To: someone123@gmail.com");
        Is("Replies to another Gmail address are a warning", check.Verdict == Level.Warn && Find(check, "Reply-To").Level == Level.Warn);
        Is("Replies to the same Gmail address are fine", free("Alex <alex.boss@gmail.com>\nReply-To: AlexBoss@gmail.com").Verdict == Level.Pass);
        foreach (var place in new[] { "yahoo.co.uk", "outlook.fr", "gmx.de" })
            Is("A name showing another address at " + place + " is a warning", SenderCheck.Run("Authentication-Results: mx.corp.example; dmarc=pass header.from=" + place + "\n" + stranger + System.Text.RegularExpressions.Regex.Replace(body, "(?m)^From: .*$", "From: \"boss@" + place + "\" <someone123@" + place + ">")).Verdict == Level.Warn);
        Is("One company's own addresses can differ", SenderCheck.Run("Authentication-Results: mx.corp.example; dmarc=pass header.from=example.com\n" + stranger + System.Text.RegularExpressions.Regex.Replace(body, "(?m)^From: .*$", "From: \"sales@example.com\" <billing@example.com>\nReply-To: help@example.com")).Verdict == Level.Pass);
        Is("The same results without tricks still pass", at("spf=pass (ok) smtp.mailfrom=\"a b\"@example.com") == Level.Pass);

        // Yahoo's and iCloud's layouts, rebuilt with made-up names
        var yahoo = "Authentication-Results: atlas-production.example.yahoo.com; dkim=pass header.i=@example.com; spf=pass smtp.mailfrom=example.com; dmarc=pass(p=REJECT) header.from=example.com;\nX-Apparently-To: lee.hidden@yahoo.com; Tue, 1 Dec 2026 15:00:06 +0000\nReturn-Path: <bounce+lee.hidden=yahoo.com@example.com>\nReceived: from 198.51.100.7 (EHLO mail.example.com) by 10.1.2.3 with SMTPs (version=TLS1_3 cipher=X); Tue, 1 Dec 2026 15:00:05 +0000" + body;
        check = SenderCheck.Run(yahoo);
        Is("Yahoo's results are recognized", check.Verdict == Level.Pass);
        Is("Shows what the server called itself in an EHLO", check.Hops[0].Claimed == "mail.example.com" && check.Hops[0].FromIp == "198.51.100.7" && !check.Hops[0].Mismatch);
        Is("Hides a Yahoo recipient who isn't in To", !Report.Build(check, "Test", true, true, true, true, true, new System.Collections.Generic.Dictionary<string, IpInfo>()).Contains("lee.hidden"));
        Is("Yahoo's name on results a sender added doesn't pass", SenderCheck.Run(yahoo.Substring(yahoo.IndexOf("Received:")).Replace("\nFrom:", "\n" + yahoo.Substring(0, yahoo.IndexOf('\n')) + "\nFrom:")).Verdict != Level.Pass);
        foreach (var server in new[] { "mailhost", "10.0.0.5" })
            foreach (var writer in new[] { "mx.google.com", "mx.yahoo.com", "dmarc.icloud.com" })
                Is("A big provider's name on fake results doesn't pass at a small server: " + writer + " by " + server, SenderCheck.Run((stranger + sureFake + body).Replace("by mx.corp.example", "by " + server).Replace("Authentication-Results: mx.corp.example", "Authentication-Results: " + writer)).Verdict == Level.Warn);
        check = SenderCheck.Run(Gmail.Replace("app-7 (unknown [10.2.3.4])", "app-7 (unknown [192.0.2.77])") + "\nX-Originating-IP: [192.0.2.78]");
        Is("Addresses the sender could have made up are shown but never sent out", check.FindAddresses().Contains("192.0.2.77") && check.FindAddresses().Contains("192.0.2.78") && string.Join(",", check.FindLookups()) == "198.51.100.7");
        var crowd = string.Join("\n", Enumerable.Range(1, 60).Select(i => "Received: from a" + i + ".google.com (a" + i + ".google.com [198.51.100." + i + "]) by mx.google.com with ESMTPS id 1; Tue, 1 Dec 2026 15:00:05 +0000"));
        Is("One click looks up a limited number of addresses", SenderCheck.Run(crowd + body).FindLookups().Count == LookupSettings.MostAddresses);
        System.Func<string, string> hide = text => Report.Build(SenderCheck.Run(text), "Test", true, true, true, true, true, new System.Collections.Generic.Dictionary<string, IpInfo>());
        var tenantUser = hide(stranger.Replace(" id 1;", " id 1 for <lee.hidden@contoso.mail.onmicrosoft.com>;") + "\nReturn-Path: <bounce+lee.hidden=contoso.mail.onmicrosoft.com@example.net>" + body);
        Is("Hides the name in a Microsoft 365 tenant address", !tenantUser.Contains("lee.hidden") && !tenantUser.Contains("contoso"));
        Is("Hides the owner of a forwarded Gmail address", !hide(stranger + "\nReturn-Path: <lee.hidden+caf_=sam=corp.example@gmail.com>" + body).Contains("lee.hidden"));
        foreach (var place in new[] { "corp.example", "outlook.com" })
            Is("Hides a recipient named only in a mailing list's bounce address at " + place, !hide((stranger + "\nReturn-Path: <list-bounces+lee.hidden=" + place + "@lists.example.org>" + body).Replace("To: sam@corp.example", "To: list@lists.example.org")).Contains("lee.hidden"));
        var onlyDomain = hide("X-Results: smtp.rcpttodomain=corp.example smtp.mailfrom=billing@example.com\n" + stranger + body.Replace("To: sam@corp.example", "To: billing@example.com").Replace("Subject: Hello", "Subject: Invoice for lee.hidden@corp.example").Replace("From: Bank", "From: \"lee.hidden@corp.example\""));
        Is("Hides a recipient's address that only the subject and sender name show", !onlyDomain.Contains("lee.hidden") && onlyDomain.Contains("billing@example.com"));
        foreach (var to in new[] { "lee.hidden+news@corp.example", "lee.hidden@corp.example" })
            Is("Hides a plus address inside a bounce address, sent to " + to, !hide((stranger + "\nReturn-Path: <bounces+123-lee.hidden+news=corp.example@mail.shop.example>" + body).Replace("To: sam@corp.example", "To: " + to)).Contains("lee.hidden"));
        var dotted = hide("Authentication-Results: mx.corp.example; spf=pass smtp.mailfrom=john.smith@example.net\nX-Other: 1\n" + stranger + "\nReceived-SPF: pass smtp.mailfrom=bounce+lee.hidden=corp.example@example.net envelope-from=jane.doe@example.net" + body);
        Is("Keeps a sender with a dot in the name, and still hides the recipient", dotted.Contains("smtp.mailfrom=john.smith@example.net") && dotted.Contains("envelope-from=jane.doe@example.net") && !dotted.Contains("lee.hidden"));
        var self = hide((stranger + "\nDelivered-To: lee.hidden@corp.example\nDelivered-To: other@example.org" + body).Replace("From: Bank <billing@example.com>", "From: Lee Hidden <lee.hidden@corp.example>").Replace("To: sam@corp.example", "To: lee.hidden@corp.example"));
        Is("Hides a recipient whose own address was faked as the sender", !self.Contains("lee.hidden@"));
        var cc = hide((stranger + "\nX-Results: smtp.rcpttodomain=corp.example" + body).Replace("billing@example.com", "lee.hidden@corp.example").Replace("To: sam@corp.example", "To: lee.hidden@corp.example\nCc: other@example.org"));
        Is("Hides your own address when only your domain was recorded", !cc.Contains("lee.hidden") && !cc.Contains("From: Bank <lee"));
        foreach (var filler in new[] { new string('a', 300000), new string('=', 300000), string.Concat(Enumerable.Repeat("a.b=c", 60000)) })
        {
            timer.Restart();
            var giant = hide((stranger + body).Replace("Subject: Hello", "Subject: " + filler).Replace("To: sam@", "To: Sam Lee <sam@") + "\nReturn-Path: <" + filler + "@example.org>");
            Is("A giant subject doesn't freeze the report (" + timer.ElapsedMilliseconds + " ms)", timer.ElapsedMilliseconds < 5000 && giant.Contains("letters long"));
        }
        var common = hide((stranger + body).Replace("To: sam@corp.example", "To: Info <info@corp.example>"));
        Is("A recipient called Info doesn't blank out the report's labels", common.Contains("[INFO]") && !common.Contains("[["));
        var sameName = hide((stranger + body).Replace("billing@example.com", "sam@example.com").Replace("To: sam@corp.example", "To: Sam <sam@corp.example>\nX-Note: Sam").Replace("Subject: Hello", "Subject: Hello Sam"));
        Is("A shared first name keeps the sender's address and still hides the name", sameName.Contains("sam@example.com") && sameName.Contains("Subject: Hello [recipient name]"));
        Is("Hides a recipient's address with extra text after a plus sign", !hide(stranger + "\nReturn-Path: <lee.hidden+news@example.net>\nDelivered-To: lee.hidden@example.net" + body).Contains("lee.hidden"));
        var icloud = "Received: from p00-icloudmta-1 by p00-mailgateway-2 with SMTP id 1; Tue, 1 Dec 2026 15:00:07 +0000\nAuthentication-Results: bimi.icloud.com; bimi=skipped\nAuthentication-Results: dmarc.icloud.com; dmarc=pass header.from=example.com\nX-DMARC-Policy: v=DMARC1; p=reject\nAuthentication-Results: dkim-verifier.icloud.com; dkim=pass header.d=example.com\nAuthentication-Results: spf.icloud.com; spf=pass smtp.mailfrom=example.com\nReceived: from mail.example.com (unknown [198.51.100.7]) by p00-icloudmta-1 (Postfix) with ESMTPS id 1; Tue, 1 Dec 2026 15:00:05 +0000" + body;
        check = SenderCheck.Run(icloud);
        Is("iCloud's separate results are put together", check.Verdict == Level.Pass && Find(check, "SPF").Level == Level.Pass && Find(check, "DKIM").Level == Level.Pass);
        Is("iCloud's separate results are all shown at the stop", string.Join(",", MailRoute.DescribeChecks(check.Hops[0])) == "SPF pass,DKIM pass,DMARC pass");
        Is("iCloud's own servers aren't taken for the sender", check.Hops.Single(h => h.IsOrigin).FromIp == "198.51.100.7");

        Console.WriteLine("Smaller fixes (new in 1.5)");
        Is("Wide symbols and invisible letters can't hide an address in the name", new[] { "ceo\uFF20example.org", "ceo@exam\u00ADple.org", "ceo@exam\u200Cple.org" }.All(n => SenderCheck.Run(Gmail.Replace("=?UTF-8?Q?Caf=C3=A9_Example?=", n)).Verdict == Level.Fail));
        Is("A broken letter in the name doesn't crash", SenderCheck.Run("From: a\uD800b <a@example.com>") != null);
        Is("A name with a character that isn't text doesn't crash", SenderCheck.Run("From: =?utf-8?B?77++?= <a@example.com>").FromText.Contains("a@example.com") && SenderCheck.Run("From: a\uFFFEb\uFFFFc\uFDD0 <a@example.com>") != null);
        Is("A date in other digits is unreadable, not a crash", Find(SenderCheck.Run(Gmail.Replace("Date: Tue, 1 Dec 2026", "Date: Tue, 1 Dec \u0662\u0660\u0662\u0666")), "Date").Result == "Not readable");
        Is("An ARC number in other digits doesn't crash", SenderCheck.Run(Inky.Replace("i=2;", "i=\u0662;")) != null);
        var noSpf = SenderCheck.Run(Gmail.Replace("spf=pass (google.com: domain of bounce@mailer.example.net designates 198.51.100.7 as permitted sender)", "spf=none (google.com: bounce@mailer.example.net does not designate permitted sender hosts)"));
        Is("Gmail's results without an address stay on Gmail's own stop", noSpf.Hops[0].Checks.Count == 0 && noSpf.Hops[1].Checks.Count > 0 && noSpf.Hops[1].ChecksConfirmed);
        Is("Results without any route don't crash", SenderCheck.Run("Authentication-Results: mx.google.com; spf=none; dmarc=pass header.from=example.com\nFrom: a@example.com").Verdict == Level.Warn);
        var offline = Stopwatch.StartNew();
        new IpLookup((a, s) => { throw new HttpRequestException(); }).Look(new IpInfo { Ip = "198.51.100.9" }, true, () => { }, CancellationToken.None).Wait();
        Is("Having no internet is noticed quickly (" + offline.Elapsed.TotalSeconds.ToString("0") + " s)", offline.Elapsed.TotalSeconds < 15);
        var lost = SenderCheck.Run(string.Join("\n", Microsoft365.Split('\n').Select(l => l.Trim())));
        Is("Microsoft's phishing mark survives lost indents", Find(lost, "Microsoft 365 filter")?.Result == "HPHISH");
        var signed = "DKIM-Signature: v=1; d=example.com; h=Date:Message-ID:Subject:To:\nFrom:Sender:Reply-To:Cc:\nSubject:Date; bh=abc=\n" + string.Join("\n", Gmail.Split('\n').Select(l => l.Trim()));
        check = SenderCheck.Run(signed);
        Is("A signature's list of names survives lost indents", check.Verdict == Level.Pass && check.Headers.Named("From").Count == 1 && check.Subject == "Your December newsletter");
        Is("Real headers right after a signature are still read", SenderCheck.Run("DKIM-Signature: v=1; bh=a; h=From:To\nFrom: a@example.com\nSubject: Hi").Headers.All.Count == 3);
        Is("A paste where every line is indented still works", SenderCheck.Run(string.Join("\n", Gmail.Split('\n').Select(l => "    " + l))).Verdict == Level.Pass);
        var mapped = SenderCheck.Run("Received: from [198.51.100.7] (h.example.com [::ffff:198.51.100.7]) by mx.example.com with UTF8SMTPSA id 1; Tue, 1 Dec 2026 15:00:05 +0000").Hops[0];
        Is("One address written two ways is not a mismatch", mapped.FromIp == "198.51.100.7" && !mapped.Mismatch && mapped.SignedIn);
        Is("HTTPS counts as encrypted", SenderCheck.Run(Microsoft365).Hops.Last().Encrypted);
        Is("An empty Reply-To is ignored", Find(SenderCheck.Run(Gmail + "\nReply-To: <>"), "Reply-To") == null);
        var shortId = Report.Build(SenderCheck.Run(stranger + body), "Test", true, true, false, false, true, new System.Collections.Generic.Dictionary<string, IpInfo>());
        Is("A short server ID doesn't blank out numbers", shortId.Contains("1. 2026-12-01") && !shortId.Contains("[server ID]"));
        var stopping = new CancellationTokenSource();
        var halted = new IpInfo { Ip = "198.51.100.9" };
        var halting = new IpLookup(async (a, s) => { await Task.Delay(60000, s); return ""; }).Look(halted, true, () => { }, stopping.Token);
        stopping.Cancel();
        try { halting.Wait(10000); } catch (AggregateException) { }
        Is("A stopped lookup doesn't claim to be still checking", halting.IsCanceled && halted.Failed.Count == 6 && MailRoute.DescribeBlocklists(halted) == "Could not be checked");
        var many = new System.Text.StringBuilder();
        for (int i = 0; i < 3000; i++) many.Append("Received: from a.example (a.example [198.51.100.7]) by b.example\nAuthentication-Results: b.example; spf=pass\n");
        timer.Restart();
        SenderCheck.Run(many + body.Trim());
        Is("Thousands of fake stops don't freeze it (" + timer.ElapsedMilliseconds + " ms)", timer.ElapsedMilliseconds < 5000);

        Console.WriteLine("Redacted report (new in 1.4)");
        check = SenderCheck.Run(Relayed);
        var none = new System.Collections.Generic.Dictionary<string, IpInfo>();
        var hidden = Report.Build(check, "Test", true, true, true, true, true, none);
        var leaks = new[] { "sam.lee", "Sam Lee", "contoso", "aaaabbbb", "0a1b2c3d", "4Dq1Zz2abc" }.Where(s => hidden.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        Is("Hides recipients, tenant and message IDs" + (leaks.Count == 0 ? "" : ": " + string.Join(", ", leaks)), leaks.Count == 0);
        Is("Keeps the evidence about the sender", hidden.Contains("198.51.100.94") && hidden.Contains("alex@example.org") && hidden.Contains("100.24.129.5") && hidden.Contains("_NmP"));
        Is("The full report still has everything", Report.Build(check, "Test", true, true, true, true, false, none).Contains("sam.lee@contoso.example"));
        var toSelf = SenderCheck.Run(Relayed.Replace("To: \"Sam Lee\" <sam.lee@contoso.example>", "To: alex@example.org"));
        hidden = Report.Build(toSelf, "Test", true, true, true, true, true, none);
        Is("Keeps a sender who put their own address in To", hidden.Contains("From: Alex <alex@example.org>") && !hidden.Contains("contoso"));
        Is("Keeps mail server names when the recipient uses Outlook.com", Report.Build(SenderCheck.Run(Relayed.Replace("contoso.example", "outlook.com")), "Test", true, true, true, true, true, none).Contains("protection.outlook.com"));

        Console.WriteLine("Files and report");
        var folder = Path.Combine(Path.GetTempPath(), "email-header-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var eml = Path.Combine(folder, "sample.eml");
            File.WriteAllText(eml, Gmail + "\r\n\r\nFrom: fake@example.org\r\nHello");
            Is("Opens an .eml file and skips the message", EmailHeaders.Parse(EmailHeaders.ReadFile(eml)).Named("From").Count == 1);
            var msg = Path.Combine(folder, "sample.msg");
            File.WriteAllBytes(msg, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0, 0, 0, 0 });
            Is("Explains that .msg files can't be read", Error(() => EmailHeaders.ReadFile(msg)).Contains(".msg"));
            File.WriteAllBytes(msg, new byte[] { 0x50, 0x4B, 3, 4, 0, 0 });
            Is("Explains that other files can't be read", Error(() => EmailHeaders.ReadFile(msg)).Contains(".eml"));
            File.WriteAllBytes(msg, new byte[0]);
            Is("An empty file doesn't crash", EmailHeaders.ReadFile(msg) == "");
        }
        finally { Directory.Delete(folder, true); }
        check = SenderCheck.Run(Microsoft365);
        var report = Report.Build(check, "Test", true, true, false, false, false, new System.Collections.Generic.Dictionary<string, IpInfo>());
        Is("Report has only the ticked sections", report.Contains("What we found") && report.Contains("Delivery path, oldest first") && !report.Contains("All headers"));

        if (args.Length > 0) TestWindow(args[0], args.Length > 1 && args[1] == "hidden");
        Console.WriteLine();
        Console.WriteLine(failed == 0 ? "RESULT: [PASS] " + passed + " tests passed." : "RESULT: [FAIL] " + failed + " of " + (failed + passed) + " tests failed.");
        Environment.Exit(failed == 0 ? 0 : 1);
    }

    // Ask the real RIPEstat about two well-known public addresses: Tests.exe live
    static void TestLive()
    {
        foreach (var ip in new[] { "88.198.0.1", "100.24.129.5" })
        {
            var info = new IpInfo { Ip = ip };
            var timer = Stopwatch.StartNew();
            new IpLookup().Look(info, ip == "88.198.0.1", () => { }, CancellationToken.None).Wait();
            Console.WriteLine(ip + " took " + timer.Elapsed.TotalSeconds.ToString("0") + " s");
            Console.WriteLine("  Location: " + info.Location + "\r\n  " + string.Join("\r\n  ", MailRoute.DescribeOwner(info)) + "\r\n  Name: " + info.ServerName + "\r\n  Abuse: " + info.Abuse + "\r\n  Blocklists: " + MailRoute.DescribeBlocklists(info) + "\r\n  Could not get: " + string.Join(", ", info.Failed));
            Is("Got the country and owner", info.Country != "" && info.Owner != "" && info.Network != "");
        }
        Console.WriteLine(failed == 0 ? "RESULT: [PASS] The real lookups work." : "RESULT: [FAIL] " + failed + " lookups are missing facts.");
        Environment.Exit(failed == 0 ? 0 : 1);
    }

    // Made-up answers in the layout RIPEstat really uses
    static Task<string> Answer(string address, CancellationToken stop)
    {
        if (!address.StartsWith("https://stat.ripe.net/data/")) throw new InvalidOperationException("Unexpected address");
        bool german = address.Contains("198.51.100.9");
        string data = address.Contains("maxmind") ? (german ? "'located_resources':[{'locations':[{'country':'DE','city':'Falkenstein'}]}]" : "'located_resources':[{'locations':[{'country':'US','city':''}]}]")
            : address.Contains("prefix-overview") ? (german ? "'resource':'198.51.100.0/24','asns':[{'asn':64500,'holder':'EXAMPLE-AS'}]" : "'resource':'100.24.0.0/13','asns':[{'asn':64501,'holder':'EXAMPLE-CLOUD'}]")
            : address.Contains("whois") ? (german
                ? "'authorities':['ripe'],'records':[[{'key':'inetnum','value':'198.51.100.0/24'},{'key':'netname','value':'EXAMPLE'},{'key':'descr','value':'Example Hosting GmbH'},{'key':'country','value':'DE'},{'key':'created','value':'2010-02-03T10:00:00Z'}]]"
                : "'authorities':['arin'],'records':[[{'key':'NetRange','value':'100.0.0.0 - 100.127.255.255'},{'key':'CIDR','value':'100.0.0.0/9'},{'key':'Organization','value':'Bigger Block'}],[{'key':'CIDR','value':'100.24.0.0/13'},{'key':'NetName','value':'EXC-NET'},{'key':'Organization','value':'Example Cloud Inc. (EXC)'}],[{'key':'OrgName','value':'Example Cloud Inc.'},{'key':'Country','value':'US'}]]")
            : address.Contains("reverse") ? "'result':['static.example.net'],'error':''"
            : address.Contains("abuse") ? "'abuse_contacts':['abuse@example.net']"
            : "'pending_results':false,'blocklists':{'a':{'name':'List','operator':'Example'}},'data':{'a':{'status':'listed'},'b':{'status':'notlisted'},'c':{'status':'failed:SECRETKEY.example'}}";
        return Task.FromResult(("{'status':'ok','data':{" + data + "}}").Replace('\'', '"'));
    }

    // Open the real window, use it the way a person would, and photograph it
    static void TestWindow(string folder, bool hidden)
    {
        Console.WriteLine("The window");
        Directory.CreateDirectory(folder);
        Application.EnableVisualStyles();
        using (var form = new MainForm())
        {
            // Full size, even if this computer's screen is small
            form.MinimumSize = new Size(Theme.Scale(1036), Theme.Scale(859));
            if (hidden) Call(form, "CreateControl", true);
            else form.Show();
            var input = Part<TextBox>(form, "inputBox");
            var verdict = Part<Label>(form, "verdictLabel");
            var grid = Part<DataGridView>(form, "grid");
            Button copy = Part<Button>(form, "copyButton"), save = Part<Button>(form, "saveButton"), clear = Part<Button>(form, "clearButton");
            Is("Starts empty with the report buttons off", input.Text == "" && !copy.Enabled && !save.Enabled);
            Photograph(form, folder, "empty");
            int buttonTop = Part<Button>(form, "routeButton").Parent.Top;

            // The result appears by itself after pasting
            Paste(input, Gmail);
            Is("Pasting shows a pass", verdict.Text.StartsWith("[PASS]") && copy.Enabled && save.Enabled);
            Is("Buttons stay in place when a result appears", Part<Button>(form, "routeButton").Parent.Top == buttonTop);
            Photograph(form, folder, "pass");
            Paste(input, Microsoft365);
            Is("Pasting another email shows a fail", verdict.Text.StartsWith("[FAIL]"));
            var label = grid.Rows.Cast<DataGridViewRow>().Select(r => r.Cells[0]).First(c => Convert.ToString(c.Value) == "WARN");
            int needed = TextRenderer.MeasureText("WARN", label.InheritedStyle.Font).Width, room = label.OwningColumn.Width - label.InheritedStyle.Padding.Horizontal;
            Is("WARN stays on one line (needs " + needed + ", has " + room + ")", Convert.ToString(label.FormattedValue) == "WARN" && needed <= room);
            Photograph(form, folder, "fail");
            Paste(input, Inky);
            Photograph(form, folder, "inky");

            // The relayed email, before and after a lookup
            Paste(input, Relayed);
            Photograph(form, folder, "relayed");
            Call(Part<Button>(form, "routeButton"), "OnClick", EventArgs.Empty);
            Is("The first stop shows both addresses", Convert.ToString(grid.Rows[0].Cells[3].Value).StartsWith("198.51.100.94\r\nDoesn't match 127.0.0.1") && FitsColumns(grid));
            Photograph(form, folder, "relayed-route");
            Paste(input, "X-Note: \"=HYPERLINK(1)\"\nSubject: =HYPERLINK(\"https://bad.example\",\"Open\")\n" + Relayed.Replace("Subject:", "X-Old-Subject:"));
            Call(Part<Button>(form, "headersButton"), "OnClick", EventArgs.Empty);
            grid.SelectAll();
            var copied = grid.GetClipboardContent().GetText();
            Is("A copied row can't start a formula in Excel", copied.Contains("\t'=HYPERLINK(") && copied.Contains("\t'\"=HYPERLINK(") && !copied.Contains("\t="));
            Call(Part<Button>(form, "routeButton"), "OnClick", EventArgs.Empty);
            Paste(input, Inky);

            // Look up addresses with made-up answers, then show every table they fill in
            var looking = (Task)typeof(MainForm).GetMethod("LookUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { new IpLookup(Answer) });
            for (int i = 0; i < 200 && !looking.IsCompleted; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Is("Lookup fills in the IP details", looking.Status == TaskStatus.RanToCompletion && Convert.ToString(grid.Rows[0].Cells[1].Value) == "Falkenstein, Germany" && Part<Label>(form, "lookupLabel").Text == "Done");
            Photograph(form, folder, "ip-details");

            // Stop a lookup that never answers
            var stuck = (Task)typeof(MainForm).GetMethod("LookUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { new IpLookup(async (a, s) => { await Task.Delay(60000, s); return ""; }) });
            var lookupButton = Part<Button>(form, "lookupButton");
            Is("The button becomes Stop during a lookup", lookupButton.Text == "Stop" && lookupButton.Enabled);
            Photograph(form, folder, "looking-up");
            Call(lookupButton, "OnClick", EventArgs.Empty);
            for (int i = 0; i < 100 && !stuck.IsCompleted; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Is("Stop ends the lookup", stuck.Status == TaskStatus.RanToCompletion && lookupButton.Text == "Look up IPs" && Part<Label>(form, "lookupLabel").Text == "Stopped");
            System.Func<bool> kept = () => verdict.Text.StartsWith("[WARN]") && Convert.ToString(grid.Rows[0].Cells[1].Value) == "Falkenstein, Germany";
            Is("Stopping a second lookup keeps the first answers", kept());
            foreach (var offline in new[] { true, false })
            {
                var again = (Task)typeof(MainForm).GetMethod("LookUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { new IpLookup((a, s) => {
                    if (offline || !a.Contains("blocklists")) throw new HttpRequestException();
                    return Task.FromResult("{\"status\":\"ok\",\"data\":{\"pending_results\":true,\"blocklists\":{},\"data\":{\"b\":{\"status\":\"notlisted\"}}}}"); }) });
                for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                if (!again.IsCompleted) Call(lookupButton, "OnClick", EventArgs.Empty);
                for (int i = 0; i < 400 && !again.IsCompleted; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                Is(offline ? "A second lookup without internet keeps the blocklist warning" : "An unfinished blocklist answer doesn't replace a finished one", again.Status == TaskStatus.RanToCompletion && kept());
            }
            var crossed = (Task)typeof(MainForm).GetMethod("LookUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { new IpLookup(async (a, s) => { if (!a.Contains("blocklists")) await Task.Delay(60000, s); return "{\"status\":\"ok\",\"data\":{\"pending_results\":true,\"blocklists\":{},\"data\":{}}}"; }) });
            for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Paste(input, Inky + "\nX-Second: 1");
            for (int i = 0; i < 100 && !crossed.IsCompleted; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Is("Pasting another email during a lookup keeps its blocklist warning", crossed.IsCompleted && verdict.Text.StartsWith("[WARN]"));
            looking = (Task)typeof(MainForm).GetMethod("LookUp", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { new IpLookup(Answer) });
            for (int i = 0; i < 200 && !looking.IsCompleted; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Call(Part<Button>(form, "routeButton"), "OnClick", EventArgs.Empty);
            Is("Delivery path shows the location", Convert.ToString(grid.Rows[0].Cells[3].Value).Contains("Falkenstein, Germany"));
            Photograph(form, folder, "route-looked-up");
            Call(Part<Button>(form, "findingsButton"), "OnClick", EventArgs.Empty);
            Photograph(form, folder, "inky-looked-up");
            Paste(input, Microsoft365);
            Call(Part<Button>(form, "routeButton"), "OnClick", EventArgs.Empty);
            Is("Delivery path lists every stop", grid.Rows.Count == 3);
            Is("IP addresses stay on one line", grid.Rows.Cast<DataGridViewRow>().All(r => SenderCheck.Run(Microsoft365).Hops[r.Index].FromIp == Convert.ToString(r.Cells[3].FormattedValue).Split('\r')[0]));
            Is("Long server names are broken to fit", FitsColumns(grid) && Convert.ToString(grid.Rows[1].Cells[2].Value).StartsWith("bn0nam01ft001.eop-nam01.prod.protection.outlook.com"));
            Photograph(form, folder, "route");
            Call(Part<Button>(form, "headersButton"), "OnClick", EventArgs.Empty);
            Is("All headers lists every header", grid.Rows.Count == SenderCheck.Run(Microsoft365).Headers.All.Count);
            Photograph(form, folder, "headers");

            // Open a file the way the Open button and dropping do
            var eml = Path.Combine(folder, "sample.eml");
            File.WriteAllText(eml, Gmail + "\r\n\r\nHello");
            typeof(MainForm).GetMethod("LoadFile", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(form, new object[] { eml });
            Is("Opening an email file shows its result", verdict.Text.StartsWith("[PASS]") && !input.Text.Contains("Hello"));
            File.Delete(eml);

            foreach (var name in new[] { "findingsBox", "routeBox", "addressBox" }) Part<CheckBox>(form, name).Checked = false;
            Is("Report buttons turn off when nothing is ticked", !copy.Enabled && !save.Enabled);
            Call(clear, "OnClick", EventArgs.Empty);
            Is("Clear empties everything", input.Text == "" && grid.Rows.Count == 0 && !copy.Enabled && !verdict.Text.Contains("["));
            Paste(input, "Hi Sam, see you at lunch.");
            Is("Ordinary writing is explained", verdict.Text.Contains("don't look like") && !copy.Enabled);
            Photograph(form, folder, "not-headers");
        }
    }

    // Check that no word is wider than its column
    static bool FitsColumns(DataGridView grid) => grid.Rows.Cast<DataGridViewRow>().SelectMany(row => row.Cells.Cast<DataGridViewCell>()).All(cell =>
        Convert.ToString(cell.FormattedValue).Split(new[] { ' ', '\r', '\n' }).All(word => TextRenderer.MeasureText(word, cell.InheritedStyle.Font, Size.Empty, TextFormatFlags.NoPadding).Width <= cell.OwningColumn.Width - cell.InheritedStyle.Padding.Horizontal));

    static void Paste(TextBox input, string text)
    {
        input.Text = text.Replace("\r", "").Replace("\n", "\r\n");
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 900) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
    }

    static void Photograph(Form form, string folder, string name)
    {
        for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        using (var picture = new Bitmap(form.Width, form.Height))
        {
            // Mono on Linux can't draw a window into a picture, so copy it from the screen there
            if (Type.GetType("Mono.Runtime") == null) form.DrawToBitmap(picture, new Rectangle(Point.Empty, form.Size));
            else using (var graphics = Graphics.FromImage(picture)) graphics.CopyFromScreen(form.Location, Point.Empty, form.Size);
            picture.Save(Path.Combine(folder, name + ".png"));
        }
    }

    static void Call(Control control, string method, object argument)
    {
        var type = argument is bool ? typeof(bool) : typeof(EventArgs);
        typeof(Control).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null, new[] { type }, null).Invoke(control, new[] { argument });
    }

    static T Part<T>(Form form, string name) => (T)typeof(MainForm).GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(form);

    static Finding Find(SenderCheck check, string name) => check.Findings.FirstOrDefault(f => f.Check == name);

    static string Error(Action action)
    {
        try { action(); return ""; }
        catch (InvalidDataException error) { return error.Message; }
    }

    static void Is(string name, bool ok)
    {
        if (ok) passed++; else failed++;
        Console.WriteLine((ok ? "  [PASS] " : "  [FAIL] ") + name);
    }
}
