# Read Aloud Studio

**简体中文** · [English](README.en.md)

在 Windows 上按句或整段练习英语朗读。程序在本机识别语音，按英式参考词典给出词和音素反馈，支持中文和英文界面。可以导入 WAV 范读、听词在原句中的读法，也可以单独重练一句，再对照段落原录音。

![跟读练习与全文预览](界面预览.jpg)

## 从源码运行

需要 Windows x64、Git、.NET 10 SDK，以及带 pip 的 Windows x64 CPython 3.11。将一份独立的 Python 安装放在项目的 `runtime\python` 下，使 `runtime\python\python.exe` 可直接运行。以下命令在仓库根目录的 PowerShell 中执行。

```powershell
.\runtime\python\python.exe -m pip install -r .\source\requirements.txt -c .\source\runtime-lock.txt
git apply --directory=runtime/python/Lib/site-packages source/OpenPronounce-en-GB.patch
.\source\Fetch-Models.ps1
.\source\Build.ps1
.\ReadAloudStudio.exe
```

英式评分补丁适用于全新安装的 OpenPronounce 1.1.0，只需应用一次。模型脚本按固定版本下载识别、评分和英音示范模型，校验权重后写入 `engine/models`。准备完成后可以离线练习。默认探测 NVIDIA GPU，也支持 CPU。

## 试一段录音

在「换句 / 换段」中选「雨后的公园」，点「导入练习录音」，打开 `samples/after-the-rain.wav`。想把这段声音用于对照时，可从「示范来源」导入同一份 WAV。

个人录音、范读和练习历史默认保存在 `%LOCALAPPDATA%\ReadAloudStudio`。完整操作见[使用说明](使用说明.txt)，引擎接口和评分实现见[开发说明](source/开发说明.txt)。

## 跟读定位与本句发音分析

整段练习时，当前词随朗读高亮，下一句从右侧进入。程序用最近几秒的声音比较原文拼写与英式读音。遇到连读、识别拆词或跳过几个词时，后面连续读出的词可以帮助重新定位。停顿时保持当前位置，文末停止滚动。分句箭头和全文预览也支持手动定位。录完后程序独立转写整段音频并评分。

录完后，在本句转写旁点 **「分析整句」**。模型同时看到完整原文与独立转写，可以把几个词放在一起，推测识别器为什么写成了另一种说法。例如 `an ice cream` 被写成 `a nice cream`，两边连起来可以同音，识别器可能把 `an` 词尾的 /n/ 划到了 `nice` 的开头。每条推测都附上对应片段和本地依据。未能解释的差异会单独列出。转写吻合时，界面会说明单凭文字无法指出具体的发音错误。

要细看某个词，可以展开「单词与音素线索」并点「解释这对音」，查看目标音与候选音的差别和练法。即使转写吻合，录音也可能留下音素线索。AI 的解释不参与评分。

顶栏「模型」可选择本地或云端服务。内置 **Qwen2.5-3B-Instruct Q4_K_M** 通过 llama.cpp 在 CPU 上按需运行，无需密钥。旧版 1.5B 的安装也受支持。源码安装可运行 `.\source\Fetch-Models.ps1 -Group coach` 获取 3B 权重与运行组件。[千问官方模型](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF)

- **OpenRouter** 预填 `qwen/qwen3.6-plus`，填入 OpenRouter 密钥即可使用。也可通过「获取模型」改选。[模型页面](https://openrouter.ai/qwen/qwen3.6-plus)
- **DeepSeek** 直连预填 `deepseek-flash`。**通义千问** 直连预填 `qwen-plus`，使用百炼工作空间的兼容接口地址和同区域密钥。[DeepSeek 接口](https://api-docs.deepseek.com/api/create-chat-completion/) · [百炼接口](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope)
- 也支持 Ollama、LM Studio、OpenAI、Google Gemini、Anthropic Claude 和自定义兼容服务。模型设置支持测试连接，Windows 按当前用户加密保存密钥。

使用云模型时，点击「分析整句」或「解释这对音」会将当前句原文、转写及相关发音线索发送给所选服务。录音、实时定位和评分在本机处理。「换句 / 换段」中的「检查原文」单独检查编辑中的草稿，由你勾选要采用的修改。

## 第三方组件

本项目使用 OpenPronounce 1.1.0 和英式评分补丁、Piper 语音、NAudio、英式词典、llama.cpp 和 Qwen2.5。内置 3B 权重采用 Qwen Research License，包含非商用条款。组件署名与许可见[许可证目录](source/licenses)，模型来源和校验值见[模型清单](source/models.json)。
