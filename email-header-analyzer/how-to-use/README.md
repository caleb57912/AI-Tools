<div align="center">

# 📖 How to use Email Header Analyzer

**Three steps, from a suspicious email to a plain answer.**

[← Email Header Analyzer](../README.md)

</div>

---

**Before you start:** don't click links, open attachments or reply to the email you are checking. Copying its headers is safe.

Then [**⬇️ download the app**](https://github.com/caleb57912/AI-Tools/releases/download/email-header-analyzer-v1.5.0/EmailHeaderAnalyzer.exe) and open it. There is nothing to install. Windows may show a warning the first time, because the app is not code-signed. If you downloaded it from this link, click **More info**, then **Run anyway**.

## 1. Copy the headers

Open the email in your mail app, then follow the row for it. Menu names can differ a little between versions, so each row links to a full guide.

| Mail app | Where to find the headers | Full guide |
|---|---|---|
| **Gmail** | More (⋮) → Show original → Copy to clipboard | [Google](https://support.google.com/mail/answer/29436) |
| **New Outlook** | More actions (…) → View → View message details | [Microsoft](https://support.microsoft.com/topic/cd039382-dc6e-4264-ac74-c048563d212c) |
| **Classic Outlook** | Open the email in its own window → File → Properties → the **Internet headers** box | [Google](https://support.google.com/mail/answer/29436) |
| **Yahoo** | More → View Raw Message | [Yahoo](https://help.yahoo.com/kb/SLN36735.html) |
| **Apple Mail** | View → Message → All Headers | [Google](https://support.google.com/mail/answer/29436) |

Select everything that opens and copy it. The app skips the message itself and reads only the headers.

## 2. Paste them and read the result

Paste into the box at the top. The answer appears by itself. You can also drop an `.eml` file on the window.

| Result | What it means | What to do |
|---|---|---|
| 🟢 **PASS** | The email really came from the domain it shows | Check that it is the domain you expect. Scammers can pass with a domain they own |
| 🟠 **WARN** | Something isn't proven or looks unusual | Read the orange rows before you trust it |
| 🔴 **FAIL** | A check failed, so the sender may be fake | Don't click or reply. Contact the sender another way |

The **Why** line says what decided it. The table explains each check, with the worst first.

### 🗺️ Delivery path

Click **Delivery path** to see every server the email passed through, oldest first. The shaded row is the likely true source. Stops marked "Claimed by the sender" can be made up.

### 🌍 Who owns the servers

Click **Look up IPs** to see the country, owner and abuse contact for each address your mail provider can vouch for. Addresses the sender could have made up are left out. This is the only step that uses the internet. It sends only public IP addresses to [RIPEstat](https://stat.ripe.net/). RIPEstat also sees your own internet address.

The owner of an address may be able to tell that someone looked it up. If a sender used a different address for each person, that can show it was you.

Locations are estimates, and they show where the server is, not the person. Don't block an address marked "shared". Many honest senders use it too.

## 3. Keep a report (optional)

Tick the parts you want, then click **Copy report** or **Save report**.

**Hide private details** is ticked at the start. It hides recipients, tenant IDs and message IDs. Names written in the subject can remain, so read the report before you share it.

---

<div align="center">

[← Email Header Analyzer](../README.md) · [Source code](../source/) · [All tools](../../README.md)

</div>
