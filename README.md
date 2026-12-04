# Stefn

**[Download for Windows x64 (ZIP · v1.0.0-r2)](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.0.0-r2/Stefn-1.0.0-win-x64-update.zip?sha=a07321ec)** · [Install or update](#install-or-update-on-windows) · [Latest release](https://github.com/hinahinako39/ReadAloudStudio/releases/latest)

[简体中文](README.zh-CN.md) · **English**

**Read a passage aloud and see which sentence to practise next.** Stefn transcribes each sentence and gives you feedback on individual words. Once you download the speech models, you can practise and get a score offline without a language model or an API key.

![A scored reading with “think” marked in the second sentence, feedback on its first sound on the right, and a single-sentence practice button below the microphone](docs/images/feedback-en.png)

In this recording, the transcript gets *think* right, but the pronunciation feedback suggests its opening /θ/ sounded closer to /s/. Select the word to hear your own recording, then use the button beneath the microphone to practise just that sentence.

## Start on Home

![Stefn Home on first use, with the first sample sentence, the daily goal and a practice list](docs/images/home-en.png)

- **Continue reading.** Press Space on Home to reopen your latest reading. For a passage, Stefn selects the sentence with the lowest reliable score. On your first visit, Space opens a built-in sample.
- **Today's practice list.** Home suggests sentences to revisit and picks an unread sample that gives you practice with your weaker sounds. The list keeps its order for the day and ticks off completed items. The daily goal starts at 20 sentences. Use **Adjust goal** to choose 5–100. Each reliably scored sentence counts, including a retake. Saved recordings awaiting review still count towards your recording total and practice streak.
- **Progress.** Choose 7 days, 30 days or a year to see daily average scores and minutes recorded. The sound map covers 44 British English sounds. A sound needs at least 10 observations for a rating and counts as mastered at 85% accuracy. Select a sound to see what it was confused with and in which words. The recording history lets you reopen a reading, view a passage report or compare two takes of the same text.

## Install or update on Windows

Download the `Stefn-<version>-win-x64-update.zip` asset from [GitHub Releases](https://github.com/hinahinako39/ReadAloudStudio/releases/latest). It includes the desktop app, practice engine, dictionary and text library. First-time setup downloads PyTorch and the two speech models for transcription and pronunciation scoring. Qwen is an optional download and starts disabled. Once the speech models are installed, transcription and scoring work offline without a language model or API key.

**Existing installation.** Close Stefn and extract the contents over the folder containing `ReadAloudStudio.exe`. Reopen the app to use your existing runtime, models and practice history.

**First installation.** On Windows x64, extract the entire ZIP to a writable folder. Open PowerShell in that folder and run the following command while connected to the internet.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-Stefn.ps1
```

When you see `Setup complete`, open `ReadAloudStudio.exe`. Setup downloads several GB and defaults to CPU scoring. Append `-Cuda` for NVIDIA acceleration or `-WithCoach` to download Qwen, then explicitly select it in the app for local AI explanations. The options can be combined. Use the same CPU/CUDA option when retrying. Setup reuses installed dependencies and verified model files.

## Build and run from source

<a name="从源码运行"></a>
[简体中文 · 从源码运行](README.zh-CN.md#从源码运行)

You need Windows x64, Git, the .NET 10 SDK and a standalone 64-bit installation of CPython 3.11 with pip. Place the Python installation in `runtime\python` so that `runtime\python\python.exe` runs directly. Run these commands in PowerShell from the repository root.

```powershell
.\runtime\python\python.exe -m pip install -r .\source\requirements.txt -c .\source\runtime-lock.txt
git apply --directory=runtime/python/Lib/site-packages source/OpenPronounce-en-GB.patch
.\source\Fetch-Models.ps1
.\source\Build.ps1
.\ReadAloudStudio.exe
```

Apply the British English scoring patch once to a fresh installation of OpenPronounce 1.1.0. The model download script fetches pinned versions of the speech recognition and pronunciation assessment models. It checks the model weights and stores them in `engine/models`. After setup, you can practise offline. The app uses an NVIDIA GPU when available and can also run on the CPU.

## Score your own WAV recording

1. In **Read Aloud**, choose **Change text**, select or enter the text you recorded, then click **Use this text**.
2. On the recording desk below the text, choose **More** → **Import my recording** and open your own WAV file to see its independent transcript and scores.
3. To use the same WAV as a model reading, choose **Import model WAV** from the same menu. Select a word, then choose **Hear in context** to hear it with its neighbours.

To hear Cori or the Northern English voice, choose it and start playback. Confirm the first download for that voice. Installed voices remain available offline. For manual installation, run `.\source\Fetch-Models.ps1 -Group cori` or `.\source\Fetch-Models.ps1 -Group northern`.

By default, your recordings, imported model readings and practice history are stored in `%LOCALAPPDATA%\ReadAloudStudio`. More detail is available in the Chinese-language [user guide](user-guide.zh-CN.txt) and [developer notes on the engine API and scoring](source/developer-notes.zh-CN.txt).

## Follow the passage and review pronunciation

Each sentence has a numbered row on the reading page. A yellow highlight follows your words and the page scrolls vertically as you reach the next sentence. The tracker uses the script and recent speech to find your place, holds during pauses and can pick up later words after a skip. Once you finish, Stefn transcribes the audio independently and scores the recording.

Select a line number to jump to a sentence or a marked word to hear it again. A red wavy underline flags a possible pronunciation issue, a strikethrough marks a possible omission and a question mark in the margin means the sentence score needs review. After a passage of two or more sentences has been assessed, open **Passage report** at the foot of the page to replay each sentence or practise a low-scoring one. If you have a previous reliably scored recording of the same passage, the report also shows how your scores changed.

After recording, choose **Analyse the sentence** beside the transcript. The model compares the complete reference with the independent transcript and can consider several words together. For instance, `an ice cream` and `a nice cream` can sound identical in connected speech. The recogniser may have grouped the /n/ at the end of `an` with the beginning of `nice`. Each hypothesis appears alongside the quoted stretch and its local evidence. Unexplained differences remain visible. When the texts match, the panel explains that the transcript alone cannot identify a pronunciation error.

Open **Word and sound evidence** and choose **Explain this sound pair** to explore one sound and its practice cue. Even when both texts match, the recording can contain a separate acoustic clue. AI explanations do not affect the scores.

The AI coach is off on a new installation. Once the speech models are installed, you can transcribe and score recordings offline without a language model or an API key. For AI explanations, open **Model** in the top bar, choose a local model or cloud service, and select **Use this model**. Updates retain your saved choice. To pause coaching and keep your connection settings, select **AI coach off** and save.

To run the optional **Qwen2.5-3B-Instruct Q4_K_M** example on your CPU, run `.\source\Fetch-Models.ps1 -Group coach` to download its weights and llama.cpp, then select it in the app. Existing 1.5B installations remain supported. You can skip this download when using Ollama, LM Studio or a cloud service. [Official Qwen model card](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF)

- **OpenRouter** starts with `qwen/qwen3.6-plus`. Enter an OpenRouter key to use it, or select **Find models** for alternatives. [Model page](https://openrouter.ai/qwen/qwen3.6-plus)
- **DeepSeek** starts with `deepseek-flash`. **Qwen Model Studio** starts with `qwen-plus` and uses the compatible address and region-specific key for your workspace. [DeepSeek API](https://api-docs.deepseek.com/api/create-chat-completion/) · [Model Studio endpoints](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope)
- Ollama, LM Studio, OpenAI, Google Gemini, Anthropic Claude and custom compatible services are also available. **Test connection** checks the selected model. Windows encrypts saved keys for the current user.

When a cloud model is selected, **Analyse the sentence** and **Explain this sound pair** send the current sentence, its transcript and relevant pronunciation evidence to that service. Audio, live tracking and scoring stay local. **Check grammar** in the text editor sends the draft for a separate proofreading task and lets you choose which edits to apply.

## Licensing scope

**Stefn’s own code is licensed under the GNU Affero General Public License, version 3 or, at your option, any later version (`AGPL-3.0-or-later`).** The grant covers the desktop application, practice workflows, local scoring service, optional AI coach adapters, and project-authored build scripts and tests. You may use, fork, modify and redistribute this code under the licence, including commercially. [Full licence](LICENSE) · [Covered source files](THIRD_PARTY_NOTICES.md#stefn-authored-source-code)

When distributing a covered program, retain copyright and licence notices and provide the Corresponding Source as required. If you run a modified version that users interact with over a network, offer those users the Corresponding Source for that version as required by section 13.

OpenPronounce 1.1.0 and its British English scoring patch retain the upstream AGPL terms. First-time setup downloads the Transformers dependency `regex` separately from upstream under its own licence. Redistributing a complete runtime requires a separate review of the combination. Model weights, dictionaries, reading materials, fonts, audio, images and marks have their own rights holders. The optional Qwen 3B weights carry a research-use licence. Cloud providers set their own service terms. [Third-party notices](THIRD_PARTY_NOTICES.md) · [Model sources and pinned revisions](source/models.json)
