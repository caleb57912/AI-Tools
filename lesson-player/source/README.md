<div align="center">

# 🧩 Source code

[← Lesson Player](../README.md)

</div>

---

The whole tool is one file, [`Lesson-Player.html`](Lesson-Player.html), with no outside code. Settings are in a labeled block at the top of the script.

## How it works

- **Saving** uses the File System Access API, a feature of Edge and Chrome that lets a page use a folder you pick. Notes are only written if the file still matches what was read, so another program's changes are not overwritten.
- **Offline** is enforced by the page's Content Security Policy, a rule the browser follows. It blocks every network request the page could make.
- **Typed text is never treated as code**, in the page or in the copy you share.

## Testing it

[`tests/run.ps1`](../tests/run.ps1) runs the tests in Edge and Chrome without showing a window. The [AI review workflow](../../.github/workflows/ai-review.yml) runs it on every pull request, along with the tests of the other tools. It needs [Node.js](https://nodejs.org/) and downloads one package, `playwright-core`, that drives the browser. The videos in [`tests/samples`](../tests/samples/) are computer-made test patterns.

---

<div align="center">

[← Lesson Player](../README.md) · [How to use it](../how-to-use/) · [All tools](../../README.md)

</div>
