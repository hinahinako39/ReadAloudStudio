# Stefn

**[下载 Windows x64 版（ZIP · v1.1.0）](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.1.0/Stefn-1.1.0-win-x64-update.zip)** · [SHA-256 校验文件](https://github.com/hinahinako39/ReadAloudStudio/releases/download/v1.1.0/Stefn-1.1.0-win-x64-update.zip.sha256) · [首次安装与更新](#安装或更新-windows-版) · [更新说明](https://github.com/hinahinako39/ReadAloudStudio/releases/tag/v1.1.0)

**简体中文** · [English](README.md)

**读一段英语，看看哪一句值得再练。** Stefn 在 Windows 上逐句转写、逐词批改。首次联网装好语音模型后，就能离线跟读和打分，无需大语言模型或 API 密钥。

![一次真实的整段批改，第二句选中了 think，右侧显示词首发音反馈，纸面和分数卡都能打开本段报告](docs/images/feedback-zh-CN.png)

这次录音里，独立转写认出了 *think*，发音反馈提示词首的 /θ/ 听起来更接近 /s/。点这个词可以回听录音、对照单词示范，也可以点「只重练这一句」再练第二句。

## 从首页开始

![Stefn 首页的练习示例，显示继续跟读的句子、今日目标、薄弱音和最近批改](docs/images/home-zh-CN.png)

- **继续跟读。** 在首页按空格可打开最近一次练习。上次读的是整段时，会定位到可靠评分最低的一句。第一次使用时，可以直接打开内置示例。
- **今日练习单。** 首页会推荐值得重练的句子，也会从没读过的示例中挑一篇，让你练到最近的薄弱音。当天的顺序固定，完成的项目会打勾。每日目标默认 20 句，可在「调整目标」中设为 5–100 句。整段按获得可靠评分的句数累计，单句重练也计入。已保存但仍待核对的录音计入练习次数和连续天数。
- **进步。** 按近 7 天、30 天或一年查看平均分趋势和每天的录音分钟数。音素地图覆盖 44 个英式音素，每个音至少有 10 次有效记录才显示掌握程度，准确率达到 85% 记为已掌握。选一个音可查看常被读成什么音，以及哪些词里出现过这个问题。下方的练习记录可打开原练习、查看整段报告或对比同一文本的两次录音。

## 安装或更新 Windows 版

从 [GitHub Releases](https://github.com/hinahinako39/ReadAloudStudio/releases/latest) 下载 `Stefn-版本号-win-x64-update.zip`，选择 Assets 中的更新包。包内有桌面程序、英语练习引擎、词典和文本库。首次安装会下载 PyTorch、独立转写和音素评分模型。默认不下载、不启用 Qwen；语音模型装好后，不用大语言模型或 API 密钥即可离线转写和打分。

**已有 Stefn**：关闭程序，把 ZIP 的内容解压覆盖到原安装目录（能看到 `ReadAloudStudio.exe` 的那一层），再启动程序。原有运行环境、模型和本地练习记录会保留。

**首次安装**：在 Windows x64 上将整个 ZIP 解压到可写目录，例如 `C:\Stefn`。在该目录打开 PowerShell，联网执行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install-Stefn.ps1
```

看到 `Setup complete` 后打开 `ReadAloudStudio.exe`。默认安装 CPU 版，安装过程会下载数 GB 文件。需要 NVIDIA 加速可在命令末尾加 `-Cuda`，需要下载可选的 Qwen 讲解模型可加 `-WithCoach`，安装后再到顶栏「模型」手动选用，也可同时使用。重复运行时请沿用所选的 CPU/CUDA 选项。中断后可重新执行，脚本会复用已安装的依赖和校验通过的模型文件。

## 从源码运行

需要 Windows x64、Git、.NET 10 SDK，以及带 pip 的 Windows x64 CPython 3.11。将一份独立的 Python 安装放在项目的 `runtime\python` 下，使 `runtime\python\python.exe` 可直接运行。以下命令在仓库根目录的 PowerShell 中执行。

```powershell
.\runtime\python\python.exe -m pip install -r .\source\requirements.txt -c .\source\runtime-lock.txt
git apply --directory=runtime/python/Lib/site-packages source/OpenPronounce-en-GB.patch
.\source\Fetch-Models.ps1
.\source\Build.ps1
.\ReadAloudStudio.exe
```

英式评分补丁适用于全新安装的 OpenPronounce 1.1.0，只需应用一次。模型脚本按固定版本下载识别和评分模型，校验权重后写入 `engine/models`。准备完成后可以离线练习。默认探测 NVIDIA GPU，也支持 CPU。

## 给自己的 WAV 录音评分

1. 打开「跟读」→「换句 / 换段」，选择或输入与录音对应的原文，点「使用这段文本」。
2. 在纸面下方的录音台打开「更多」→「导入练习录音」，打开自己的 WAV 文件，即可查看独立转写和评分。
3. 想用它做范读时，选「导入自己的范读」。「听句中读法」播放这个词和相邻词，片段无法可靠定位时播放整句。「听单词独立发音」会用上次选定的内置声音读出完整单词。

英音范读按声音下载。首次播放 Cori 或英格兰北部男声时，点「是」下载所选声音；已安装的声音可直接离线播放。也可分别运行 `.\source\Fetch-Models.ps1 -Group cori` 或 `-Group northern` 的对应命令。

个人录音、范读和练习历史默认保存在 `%LOCALAPPDATA%\ReadAloudStudio`。完整操作见[使用说明](user-guide.zh-CN.txt)，引擎接口和评分实现见[开发说明](source/developer-notes.zh-CN.txt)。

## 跟读定位与本句发音分析

跟读页把整段排成带行号的课文。朗读时，黄色高亮随当前词移动，读到下一句时纸面纵向跟随。程序用最近几秒的声音和原文定位，停顿时保持当前位置，跳词后可根据后续读出的词重新定位。录完后，程序从音频独立生成转写并评分。

点行号可以跳句，点标记词可以回听。红色波浪线标出值得核对的发音，删除线表示可能漏读，页边问号表示该句评分待核对。较不确定的音素差异可以在单词详情中回听。可能改变词义的读法，例如把 *think* 的词首读得像 *sink*，即使转写认出了原词，也可能标红。

练习两句及以上的整段时，纸面页脚显示已有几句获得可靠评分。全部评完并得到整段分数后，点黄色横幅里的「查看本段报告 →」，或分数卡里的「本段报告」，即可逐句回听、重练低分句。之前可靠地评过同一段时，还能对照两次的分数。

分数卡会汇总本段标记了几个词，以及最常需要复习的音。展开「评分说明」可查看停顿、时长和处理设备。整句转写与分析在录音台下方。需要关闭动效时，在顶栏「模型」的设置中打开「减少动画」即可。Stefn 也会遵循 Windows 的动画设置。

录完后，在本句转写旁点 **「分析整句」**。模型同时看到完整原文与独立转写，可以把几个词放在一起，推测识别器为什么写成了另一种说法。例如 `an ice cream` 被写成 `a nice cream`，两边连起来可以同音，识别器可能把 `an` 词尾的 /n/ 划到了 `nice` 的开头。每条推测都附上对应片段和本地依据。未能解释的差异会单独列出。转写吻合时，界面会说明单凭文字无法指出具体的发音错误。

要细看某个词，可以展开「单词与音素线索」并点「解释这对音」，查看目标音与候选音的差别和练法。即使转写吻合，录音也可能留下音素线索。AI 的解释不参与评分。

新安装默认关闭 AI 教练。装好语音模型后，无需大语言模型或 API 密钥即可离线转写和评分。需要讲解时，在顶栏「模型」选择本地模型或云端服务，然后点「使用此模型」。升级会沿用已保存的选择。在同一处选「AI 教练已关闭」并保存，可以暂停教练并保留连接设置。

如需在本机使用 **Qwen2.5-3B-Instruct Q4_K_M**，可运行 `.\source\Fetch-Models.ps1 -Group coach` 下载示例模型和 llama.cpp，再在顶栏选用。旧版 1.5B 仍受支持。使用 Ollama、LM Studio 或云端服务可以跳过这一步。[千问官方模型](https://huggingface.co/Qwen/Qwen2.5-3B-Instruct-GGUF)

- **OpenRouter** 预填 `qwen/qwen3.6-plus`，填入 OpenRouter 密钥即可使用。也可通过「获取模型」改选。[模型页面](https://openrouter.ai/qwen/qwen3.6-plus)
- **DeepSeek** 直连预填 `deepseek-flash`。**通义千问** 直连预填 `qwen-plus`，使用百炼工作空间的兼容接口地址和同区域密钥。[DeepSeek 接口](https://api-docs.deepseek.com/api/create-chat-completion/) · [百炼接口](https://www.alibabacloud.com/help/en/model-studio/compatibility-of-openai-with-dashscope)
- 也支持 Ollama、LM Studio、OpenAI、Google Gemini、Anthropic Claude 和自定义兼容服务。模型设置支持测试连接，Windows 按当前用户加密保存密钥。

使用云模型时，点击「分析整句」或「解释这对音」会将当前句原文、转写及相关发音线索发送给所选服务。录音、实时定位和评分在本机处理。「换句 / 换段」中的「检查原文」单独检查编辑中的草稿，由你勾选要采用的修改。

## 授权范围

**Stefn 自有代码采用 GNU Affero 通用公共许可证第 3 版或任何后续版本，由你选择（`AGPL-3.0-or-later`）。** 授权覆盖桌面应用、练习流程、本地评分服务、可选 AI 教练接口，以及项目编写的构建脚本和测试。你可以按许可证使用、Fork、修改和再分发这些代码，包括商业使用。[许可证全文](LICENSE) · [适用文件范围](THIRD_PARTY_NOTICES.md#stefn-authored-source-code)

分发受许可的程序时，请保留版权和许可声明，并按适用条款提供对应源码。如果你运行修改版，且用户通过网络与它交互，请按第 13 条向这些用户提供该版本的对应源码。

OpenPronounce 1.1.0 及其英式评分补丁沿用上游 AGPL。首次安装时，Transformers 的依赖 `regex` 从上游单独下载，其许可适用于该包。再分发完整运行环境时仍需核对组合分发条件。模型权重、词库、练习文本、字体、录音、图像和商标各有权利来源；可选 Qwen 3B 权重受研究用途许可约束，云端服务按提供商条款使用。[第三方声明](THIRD_PARTY_NOTICES.md) · [模型及固定版本](source/models.json)
