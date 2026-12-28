<div align="center">

<img src="images/icon.png" alt="" width="96">

# Email Header Analyzer

**Paste an email's headers and see whether the sender is real, in plain English.**

Free · Nothing to install · Works offline until you ask for an IP lookup

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>

---

## 🤔 The problem it solves

Every email carries hidden headers that show who really sent it and how it got to you. They are hard to read, and a scammer can fake parts of them. This app reads them for you and says PASS, WARN or FAIL, with the reason for each check.

## ✨ What it checks

| | |
|---|---|
| 🪪 **Is the sender real?** | SPF, DKIM and DMARC results, and whether they match the address you see |
| 🔁 **Mail filters** | When Inky passes an email on, the sender is judged by the ARC results saved before that, if your mail provider confirmed them |
| 🧭 **Checks at each step** | SPF, DKIM and DMARC at every stop that recorded them, so a fail that a relay later turned into a pass is caught |
| 🎭 **Common tricks** | A name that shows a different address, replies that go somewhere else, extra From lines, lookalike letters |
| 🛡️ **What your mail filter said** | Microsoft 365 phishing and spam marks, and SpamAssassin results |
| 🗺️ **The route** | Every server the email passed through, with times, waits and encryption. The likely true source is marked, and shared relays such as Inky and Microsoft 365 are labeled "don't block" |
| 🎯 **False claims** | A server that says it is one address but connects from another, and signs that a script sent the email |
| 🌍 **Who owns each IP** | Country, city, owner, network, server name and abuse contact, and blocklists for the likely true source |

Results found where a sender could have added them are never counted as a pass.

## 🚀 How it works

1. **Copy** the headers from your mail app. The steps for Gmail, Outlook and Yahoo are in the window.
2. **Paste** them into the app, or open an `.eml` file.
3. **Read** the result, and copy or save a report if you need one.

[**Follow the full steps →**](how-to-use/)

The first download isn't published yet. Until then, you can [build the app yourself](source/#-build-it).

## 🔒 Is it safe?

- **It works offline until you click Look up IPs.** That sends only the public IP addresses that mail servers recorded to [RIPEstat](https://stat.ripe.net/), a free service from the registry for Europe's IP addresses. Nothing else you paste is sent anywhere. Like any website, RIPEstat also sees your own internet address. The owner of an address may be able to tell that someone looked it up. If a sender used a different address for each person, that can show it was you.
- **It keeps nothing.** Only a report you choose to save is written to your computer. Reports hide recipients, tenant IDs and message IDs unless you untick **Hide private details**. Names written in the subject can remain, so read a report before you share it.
- **It opens nothing.** Links and attachments in the email are never touched.
- **The code is public.** Anyone can [read it](source/), and [GitHub builds and tests it](../.github/workflows/email-header-analyzer.yml).

## ❓ What it can't do

- IP locations are estimates, and they show where the server is, not the person.
- It reads the results your mail provider recorded. It does not repeat the checks online.
- It relies on your mail provider's servers recording who connected to them, as large providers do. A small mail server that leaves that out could be fooled.
- A PASS proves the sender's domain, not that the sender is honest. Scammers can pass with a domain they own.
- It can't open Outlook `.msg` files. Copy the headers from File > Properties instead.

---

<div align="center">

[How to use it](how-to-use/) · [Source code](source/) · [← All tools](../README.md)

</div>
