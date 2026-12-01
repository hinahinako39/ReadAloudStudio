# Read Aloud Studio

[简体中文](README.md) · **English**

Read an English sentence or passage aloud on Windows and get feedback on individual words and sounds. Speech recognition and scoring run on your computer, using a British English pronunciation dictionary as the scoring reference. The interface is available in English and Simplified Chinese.

Select a flagged word to hear your recording or listen to the word in context in a model reading. You can import your own model reading as a WAV file, practise one sentence again, and compare the new take with the same sentence from your original recording.

![The English practice screen with a flagged word, pronunciation feedback and a passage preview](英文界面预览.jpg)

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

1. In **Practice**, choose **Change text**, select **After the rain (3 sentences)**, then click **Use this text**.
2. Choose **Import my recording** and open `samples/after-the-rain.wav` to score the sample.
3. To use that WAV as a listening reference, choose **Import model WAV** under **Model reading**. Select a word in the current sentence, then choose **Hear in context** to hear it with neighbouring words.

By default, your recordings, imported model readings and practice history are stored in `%LOCALAPPDATA%\ReadAloudStudio`. More detail is available in the Chinese-language [user guide](使用说明.txt) and [developer notes on the engine API and scoring](source/开发说明.txt).

## Follow the passage and review pronunciation

During a recording, the next sentence enters from the right. The local tracker compares recent speech with the spelling and British pronunciation of the script. It can pick up later words after a skipped or misrecognised phrase, holds during pauses and stops scrolling at the end of the passage. Use the arrows or the passage preview to jump manually. The completed recording receives its own independent transcript and assessment.

After recording, choose **Analyse the sentence** beside the transcript. The model compares the complete reference with the independent transcript and can consider several words together. For instance, `an ice cream` and `a nice cream` can sound identical in connected speech. The recogniser may have grouped the /n/ at the end of `an` with the beginning of `nice`. Each hypothesis appears alongside the quoted stretch and its local evidence. Unexplained differences remain visible. When the texts match, the panel explains that the transcript alone cannot identify a pronunciation error.

Open **Word and sound evidence** and choose **Explain this sound pair** to explore one sound and its practice cue. Even when both texts match, the recording can contain a separate acoustic clue. AI explanations do not affect the scores.

Open **Model** between the assessment device and interface language. The built-in **Qwen2.5-3B-Instruct Q4_K_M** loads on demand on the CPU through llama.cpp and needs no API key. Existing installations with the older 1.5B model also remain supported. For a source installation, `.\source\Fetch-Models.ps1 -Group coach` downloads the 3B weights and runtime. [Official Qwen model card](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF)

- **OpenRouter** starts with `qwen/qwen3.6-plus`. Enter an OpenRouter key to use it, or select **Find models** for alternatives. [Model page](https://openrouter.ai/qwen/qwen3.6-plus)
- **DeepSeek** starts with `deepseek-flash`. **Qwen Model Studio** starts with `qwen-plus` and uses the compatible address and region-specific key for your workspace. [DeepSeek API](https://api-docs.deepseek.com/api/create-chat-completion/) · [Model Studio endpoints](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope)
- Ollama, LM Studio, OpenAI, Google Gemini, Anthropic Claude and custom compatible services are also available. **Test connection** checks the selected model. Windows encrypts saved keys for the current user.

When a cloud model is selected, **Analyse the sentence** and **Explain this sound pair** send the current sentence, its transcript and relevant pronunciation evidence to that service. Audio, live tracking and scoring stay local. **Check grammar** in the text editor sends the draft for a separate proofreading task and lets you choose which edits to apply.

## Third-party components

Read Aloud Studio uses OpenPronounce 1.1.0 with a British English scoring patch, British pronunciation dictionaries, Piper voices, NAudio, llama.cpp and Qwen2.5. The bundled 3B weights use the Qwen Research License, which includes a non-commercial-use condition. See the [third-party licences and credits](source/licenses) and the [model manifest](source/models.json).
