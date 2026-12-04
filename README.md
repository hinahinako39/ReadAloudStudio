# Stefn

**[Download Stefn for Windows x64 (EXE · v1.2.0)](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.2.0/Stefn-Setup.exe)** · [Portable ZIP](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.2.0/Stefn-1.2.0-win-x64-portable.zip) · [Install or update](#install-or-update-on-windows) · [Release notes](https://github.com/hinahinako39/ReadAloudStudio/releases/tag/v1.2.0)

[简体中文](README.zh-CN.md) · **English**

**Read a passage aloud and see which sentence to practise next.** Stefn transcribes each sentence and gives you feedback on individual words. Once you download the speech models, you can practise and get a score offline without a language model or an API key.

![A scored passage with “think” selected in sentence two, feedback on its first sound and two ways to open the passage report](docs/images/feedback-en.png)

In this recording the independent transcript reads *think*. The sound feedback flags its opening /θ/ as closer to /s/. Select the word to compare your recording with its model pronunciation, or choose **Practise this sentence** to try the second sentence again.

## Start on Home

![Stefn Home on first use, with the first sample sentence, the daily goal and a practice list](docs/images/home-en.png)

- **Continue reading.** Press Space on Home to reopen your latest reading. For a passage, Stefn selects the sentence with the lowest reliable score. On your first visit, Space opens a built-in sample.
- **Today's practice list.** Home suggests sentences to revisit and picks an unread sample that gives you practice with your weaker sounds. The list keeps its order for the day and ticks off completed items. The daily goal starts at 20 sentences. Use **Adjust goal** to choose 5–100. Each reliably scored sentence counts, including a retake. Saved recordings awaiting review still count towards your recording total and practice streak.
- **Progress.** Choose 7 days, 30 days or a year to see daily average scores and minutes recorded. The sound map covers 44 British English sounds. A sound needs at least 10 observations for a rating and counts as mastered at 85% accuracy. Select a sound to see what it was confused with and in which words. The recording history lets you reopen a reading, view a passage report or compare two takes of the same text.

## Install or update on Windows

**Windows installer.** Double-click `Stefn-Setup.exe` and choose **Install**. It installs for your Windows account, adds Stefn to Start and opens the first-run guide. To update an installer-based copy, close Stefn and run the new installer in the same folder.

**Portable ZIP.** Extract the whole archive to a writable folder and double-click `ReadAloudStudio.exe`. To update an existing ZIP installation, close Stefn and extract the new archive over the folder containing that executable. Your installed speech components and practice history are reused.

**On first launch**, choose your language and select **Start setup**. The guide shows the download size and required disk space before downloading Python, PyTorch and the two speech models. CPU is the default. If Stefn detects an NVIDIA GPU, you can select GPU acceleration. When setup finishes, choose a daily goal and record “I think it’s worth it.” Transcription and scoring then work offline. The optional Qwen explanation model starts disabled.

If a download stops, select **Retry**. Setup reuses installed dependencies and verified model files. To return after skipping, select **Set up now** on the page banner. Existing practice history skips the guide on upgrade. Open **Help → Replay the first-run guide** to try it again.

You can verify either download with its SHA-256 checksum. [Installer checksum](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.2.0/Stefn-Setup.exe.sha256) · [Portable ZIP checksum](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.2.0/Stefn-1.2.0-win-x64-portable.zip.sha256)

### Manual installation and troubleshooting

To prepare the speech components manually, open PowerShell in the folder containing `ReadAloudStudio.exe` and run the following command while online.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-Stefn.ps1
```

When setup finishes, open `ReadAloudStudio.exe`. Append `-Cuda` for NVIDIA acceleration or `-WithCoach` to download the optional Qwen explanation model. Select Qwen in explanation settings to enable it. Use the same CPU/CUDA option when retrying. **Open log** in the guide opens `%LOCALAPPDATA%\ReadAloudStudio\runtime.log`.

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
3. To use the same WAV as a model reading, choose **Import model WAV**. **Hear in context** plays the selected word with its neighbours, or the full sentence when the clip cannot be located. **Hear word alone** pronounces the complete word in your last selected built-in voice.

To hear Cori or the Northern English voice, choose it and start playback. Confirm the first download for that voice. Installed voices remain available offline. For manual installation, run `.\source\Fetch-Models.ps1 -Group cori` or `.\source\Fetch-Models.ps1 -Group northern`.

By default, your recordings, imported model readings and practice history are stored in `%LOCALAPPDATA%\ReadAloudStudio`. More detail is available in the Chinese-language [user guide](user-guide.zh-CN.txt) and [developer notes on the engine API and scoring](source/developer-notes.zh-CN.txt).

## Follow the passage and review pronunciation

Each sentence has a numbered row on the reading page. A yellow highlight follows your words and the page scrolls vertically as you reach the next sentence. The tracker uses the script and recent speech to find your place, holds during pauses and can pick up later words after a skip. Once you finish, Stefn transcribes the audio independently and scores the recording.

Select a line number to jump to a sentence or a marked word to hear it again. A red wavy underline marks a pronunciation worth checking, a strikethrough marks a possible omission and a question mark in the margin means the sentence score needs review. You can explore less certain sound differences in the word details. A contrast that could change the word, such as *think* sounding like *sink*, can still be flagged when the transcript matches.

For passages of two or more sentences, the footer shows how many sentences have a reliable score. When all are scored and the passage total is available, choose **View passage report →** in the yellow banner or **Passage report** in the score card. Replay a sentence, retry a low-scoring one or compare with an earlier scored reading of the same text.

The score card shows the flagged-word count and the most common sound to revisit. Expand **Scoring details** for pauses, timing and the processing device. The transcript and sentence analysis sit below the recording desk. Turn on **Reduce motion** in **Model** settings to skip the animations. Stefn also follows the Windows animation setting.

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
