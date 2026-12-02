# Stefn

[简体中文](README.md) · **English**

Stefn is a Windows app for reading English sentences and passages aloud. Speech recognition and pronunciation scoring run on your computer using a British English pronunciation dictionary. After a reading, you can listen back to a flagged word, hear it in context in a model reading and practise that sentence again. The interface is available in English and Simplified Chinese.

![Stefn Home on first use, with the first sample sentence, the daily goal and a practice list](docs/images/home-en.png)

## Start on Home

- **Continue reading.** Press Space on Home to reopen your latest reading. For a passage, Stefn selects the sentence with the lowest reliable score. On your first visit, Space opens a built-in sample.
- **Today's practice list.** Home suggests sentences to revisit and picks an unread sample that gives you practice with your weaker sounds. The list keeps its order for the day and ticks off completed items. The daily goal starts at 20 sentences. Use **Adjust goal** to choose 5–100. Each reliably scored sentence counts, including a retake. Saved recordings awaiting review still count towards your recording total and practice streak.
- **Progress.** Choose 7 days, 30 days or a year to see daily average scores and minutes recorded. The sound map covers 44 British English sounds. A sound needs at least 10 observations for a rating and counts as mastered at 85% accuracy. Select a sound to see what it was confused with and in which words. The recording history lets you reopen a reading, view a passage report or compare two takes of the same text.

## Build and run from source

You need Windows x64, Git, the .NET 10 SDK and a standalone 64-bit installation of CPython 3.11 with pip. Place the Python installation in `runtime\python` so that `runtime\python\python.exe` runs directly. Run these commands in PowerShell from the repository root.

```powershell
.\runtime\python\python.exe -m pip install -r .\source\requirements.txt -c .\source\runtime-lock.txt
git apply --directory=runtime/python/Lib/site-packages source/OpenPronounce-en-GB.patch
.\source\Fetch-Models.ps1
.\source\Build.ps1
.\ReadAloudStudio.exe
```

Apply the British English scoring patch once to a fresh installation of OpenPronounce 1.1.0. The model download script fetches pinned versions of the speech recognition, pronunciation assessment and British voice models. It checks the model weights and stores them in `engine/models`. After setup, you can practise offline. The app uses an NVIDIA GPU when available and can also run on the CPU.

## Try a sample recording

1. In **Read Aloud**, choose **Change text**, select **After the rain (3 sentences)**, then click **Use this text**.
2. On the recording desk below the text, choose **More** → **Import my recording** and open [after-the-rain.wav](samples/after-the-rain.wav) to score the sample.
3. To use the same WAV as a model reading, choose **Import model WAV** from the same menu. Select a word, then choose **Hear in context** to hear it with its neighbours.

By default, your recordings, imported model readings and practice history are stored in `%LOCALAPPDATA%\ReadAloudStudio`. More detail is available in the Chinese-language [user guide](使用说明.txt) and [developer notes on the engine API and scoring](source/开发说明.txt).

## Follow the passage and review pronunciation

Each sentence has a numbered row on the reading page. A yellow highlight follows your words and the page scrolls vertically as you reach the next sentence. The tracker uses the script and recent speech to find your place, holds during pauses and can pick up later words after a skip. Once you finish, Stefn transcribes the audio independently and scores the recording.

Select a line number to jump to a sentence or a marked word to hear it again. A red wavy underline flags a possible pronunciation issue, a strikethrough marks a possible omission and a question mark in the margin means the sentence score needs review. After a passage of two or more sentences has been assessed, open **Passage report** at the foot of the page to replay each sentence or practise a low-scoring one. If you have a previous reliably scored recording of the same passage, the report also shows how your scores changed.

After recording, choose **Analyse the sentence** beside the transcript. The model compares the complete reference with the independent transcript and can consider several words together. For instance, `an ice cream` and `a nice cream` can sound identical in connected speech. The recogniser may have grouped the /n/ at the end of `an` with the beginning of `nice`. Each hypothesis appears alongside the quoted stretch and its local evidence. Unexplained differences remain visible. When the texts match, the panel explains that the transcript alone cannot identify a pronunciation error.

Open **Word and sound evidence** and choose **Explain this sound pair** to explore one sound and its practice cue. Even when both texts match, the recording can contain a separate acoustic clue. AI explanations do not affect the scores.

Open **Model** in the top bar. The built-in **Qwen2.5-3B-Instruct Q4_K_M** loads on demand on the CPU through llama.cpp and needs no API key. Existing installations with the older 1.5B model also remain supported. For a source installation, `.\source\Fetch-Models.ps1 -Group coach` downloads the 3B weights and runtime. [Official Qwen model card](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF)

- **OpenRouter** starts with `qwen/qwen3.6-plus`. Enter an OpenRouter key to use it, or select **Find models** for alternatives. [Model page](https://openrouter.ai/qwen/qwen3.6-plus)
- **DeepSeek** starts with `deepseek-flash`. **Qwen Model Studio** starts with `qwen-plus` and uses the compatible address and region-specific key for your workspace. [DeepSeek API](https://api-docs.deepseek.com/api/create-chat-completion/) · [Model Studio endpoints](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope)
- Ollama, LM Studio, OpenAI, Google Gemini, Anthropic Claude and custom compatible services are also available. **Test connection** checks the selected model. Windows encrypts saved keys for the current user.

When a cloud model is selected, **Analyse the sentence** and **Explain this sound pair** send the current sentence, its transcript and relevant pronunciation evidence to that service. Audio, live tracking and scoring stay local. **Check grammar** in the text editor sends the draft for a separate proofreading task and lets you choose which edits to apply.

## Third-party components

Stefn uses OpenPronounce 1.1.0 with a British English scoring patch, British pronunciation dictionaries, Piper voices, NAudio, llama.cpp and Qwen2.5. The bundled 3B weights use the Qwen Research License, which includes a non-commercial-use condition. See the [third-party licences and credits](source/licenses) and the [model manifest](source/models.json).
