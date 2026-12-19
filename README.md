# Gorillas

[English](README.en.md) | 简体中文

QBasic 经典游戏 **GORILLAS 2.2 Deluxe Edition**（IBM/Microsoft 1990，Daniel Beardsmore 1997–2007 扩充，[原版与源码见作者页面](https://telcontar.net/Misc/Gorillas/)）的 Windows 重写：**.NET 11 + C# + WPF**，不依赖任何第三方库。

两只猩猩站在楼顶，按角度和力度投出会爆炸的香蕉，考虑风向、重力和楼房——先把对手炸掉的一方赢。

## 运行

只想玩的话，到 [Releases](https://github.com/lishewen/GorillasGame/releases) 下载最新的压缩包，解压后运行 `Gorillas.exe`，需要 [.NET 11 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/11.0)。

从源码运行需要 Windows 和 .NET 11 SDK。

```
dotnet run --project src/Gorillas
```

或者发布一份再运行：

```
dotnet build Gorillas.slnx -c Release
src\Gorillas\bin\Release\net11.0-windows\Gorillas.exe
```

`Gorillas.exe --data <目录>` 把设置文件和联赛表放到指定目录；不带参数时它们在 `%LocalAppData%\Gorillas`。

## 按键

| 画面 | 按键 |
| --- | --- |
| 标题、说明、片头卡片 | 任意键继续 |
| Game Setup | 方向键移动列表里的光标条，`Enter` 选中玩家；`N` 新建，`R` 改名，`Delete` 删除 |
| 局数、重力 | 数字，`Enter` 确认，`Delete` 清空；在重力一栏按 `Tab` 回到玩家列表 |
| Prepare for battle! | `V` 看片头，`P` 直接开打，`Q` 退出 |
| 对战 | 角度（0–360）`Enter`，力度（1–200）`Enter`；在力度一栏按 `Tab` 回到角度；把一栏清空后按 `Esc` 会问 *Abort game? [Y/N]* |
| 随时 | `Alt+Enter` 在无边框的最大化窗口和普通窗口之间切换 |

输入框里提前打得太快的键会被丢弃：下一栏打开时会像原版一样清空键盘缓冲。

## 画面与声音

- 仿真的 EGA `SCREEN 9`：640×350、16 色调色板、80×25 的 8×14 文字网格，游戏的调色板重映射（深蓝的天、橙色的猩猩、黄色的太阳）。
- 窗口里的画面永远是模拟屏幕的**整数倍**（设备像素），拖动窗口大小时自动取放得下的最大倍数，不会模糊。开局取主屏放得下的最大倍数，最大 3 倍。
- 文字用 Consolas（找不到时依次退到 Lucida Console、Courier New）按 8×14 点阵栅格化；框线和方块字符是手绘点阵。
- 声音是 PC 扬声器风格的方波，经软件混音后用 `waveOut` 播放，`PLAY` 和 `SOUND` 语句都照 QBasic 的规则解释。
- 猩猩和香蕉的贴图照 QBasic 的 `PUT … PSET` 原样写入，贴图里属性 0 的部分就是天空色：投掷后正是靠“双臂下垂”贴图的这片背景把举起的手臂盖掉。

EGA 640×350 的像素原本不是正方形（4:3 显像管上拉高约 1.37 倍），这里和常见的原版截图一样按正方形像素显示；太阳等用默认纵横比画的圆因此是扁的，和原始帧缓冲转储一致。

## 设置

`%LocalAppData%\Gorillas\Gorillas.ini`，第一次运行时生成，带着注释：

| 键 | 默认 | 含义 |
| --- | --- | --- |
| `UseSound` | `YES` | 出声 |
| `UseOldExplosions` | `NO` | 原版早期那种小圆点爆炸（新式爆炸会炸出弹坑） |
| `NewExplosionRadius` | `40` | 新式爆炸的半径 |
| `UseSlidingText` | `NO` | 标题、说明等文字从两侧滑入 |
| `DefaultGravity` | `17` | 设置界面里重力的默认值 |
| `DefaultRoundQty` | `4` | 默认局数 |
| `ShowIntro` | `YES` | 开机先放标题和说明画面 |
| `ForceCGA` | `NO` | 只为兼容原版的 ini 而保留，没有 CGA 模式 |

同一目录下的 `Gorillas.lge` 是联赛表（最多 20 名玩家，记录局数、胜局和平均用蕉数），格式与原版兼容。文件损坏时程序会像原版一样报告并退出，提示里附上具体原因。

## 结构

```
Gorillas.slnx
Directory.Build.props          公共属性
src/Gorillas.Core/             游戏核心，不引用 WPF
  QbScreen                     EGA 屏幕：调色板、LINE/CIRCLE/PAINT/PSET/GET/PUT、LOCATE/PRINT
  PixelFont                    8×14 点阵字体
  PlayString, QbSound          PLAY / SOUND
  GameData, GameSettings       原程序的 DATA、ini 与联赛表
  GorillasGame.*               游戏本体，按原程序的子程序分文件
  AutoAim                      重放香蕉的采样找出一记命中，供开发工具用
src/Gorillas/                  WPF 外壳
  ScreenView                   画面：整数倍放大、按键转换
  WindowGameHost               IGameHost 的窗口实现：Rest、动画节拍、键盘缓冲
  MainWindow, App              窗口与启动
tools/Gorillas.Dump            不开窗口把画面存成 PNG；生成图标
tools/Gorillas.Check           不开窗口、按真实时间跑一遍窗口层并逐像素校验
```

核心通过 `IGameHost` 拿原程序从解释器得到的东西：等待（`DelayAsync`）、动画节拍（`WaitTickAsync`，相当于 `Rest .02`）和键盘（`INKEY$`）。窗口实现把节拍对齐到显示帧上，约 50 步/秒；窗口最小化、没有帧可对齐时由定时器接手。

## 开发工具

两个工具都不弹窗口、不出声，改了代码后可以这样复查：

```
dotnet run --project tools/Gorillas.Check -- out tools/Gorillas.Check/scripts/smoke.txt
```

把游戏跑在真实的 `ScreenView` 和 `WindowGameHost` 上（视图住在一个从不显示的窗口里），按人的节奏送按键。画面怎么送到视图前和应用里一模一样：游戏一画，`QbScreen` 就发出 `Changed`，视图自己安排呈现；工具不代为呈现，只等视图做完，再用 `RenderTargetBitmap` 把窗口客户区读回来和模拟屏幕逐像素比对，并报告动画步速。全部正确时退出码为 0。工具在软件渲染下运行：硬件路径下回读会和渲染线程的上传撞车，读出撕裂的帧。它启动时还做字体自检：ASCII 以外的每个字符必须各占一个字体格子。

```
dotnet run --project tools/Gorillas.Dump -- out script tools/Gorillas.Dump/scripts/first-run.txt --seed 7
```

无头、无时钟地按脚本走完一整局，在标记处存 PNG。其他用法：

- `test` 把字体、框线字符、调色板和各绘图语句画在一张图上
- `icon` 用游戏自己的猩猩精灵生成 `gorillas.ico`（`src/Gorillas/gorillas.ico` 就是这么来的）
- `--keep` 保留 `out\data` 里的联赛表；`scripts/second-run.txt` 要在 `first-run.txt` 之后带 `--keep` 运行
- `--set 名称=值` 往 `Gorillas.ini` 里写设置，例如 `--set UseOldExplosions=YES`
- `GORILLAS_TRACE=1` 打印脚本每一步的执行

脚本语法（两个工具通用，一行一步，`#` 后是注释）：

| 步骤 | 含义 |
| --- | --- |
| `S:file.png` | 存一张画面；文件名里的 `@@` 换成流水号，`turn…` 开头的在对局结束后丢弃 |
| `K:text` | 等游戏要按键时打字；`Enter` `Tab` `Esc` `Bksp` `Del` `Up` `Down` `Left` `Right` 是键名 |
| `A` | 等游戏要按键时自动瞄准并投掷；随后存的第一帧里，投掷者必须与投掷前逐像素相同 |
| `T:n` / `D:n` | （仅 Dump）让至多 n 个动画步 / 停顿过去 |
| `W:秒` | （仅 Check）等待 |
| `P` | （仅 Check）等下一次按键提示 |

## 与原版的关系

流程、物理、文案、调色板、声音、设置和联赛表都照原版 `Gorillas.bas`（在[作者页面](https://telcontar.net/Misc/Gorillas/)的下载包里）逐句移植，包括这些原版自己的怪癖：

- 两只猩猩探测香蕉的采样点不对称：左边那只多看一个点，所以更容易被打中。
- `XPredicted` 里给右方玩家多加了 25 个像素，预测轨迹和实际投掷并不严格一致。
- 提前打进键盘缓冲的键会在下一栏打开时被清掉。
- 玩家名区分大小写，两个名字只在逐字相同时才算重名。

顺手修掉的原版毛病：

- 新建玩家后，列表里的光标条被留在了原来的位置上。
- 联赛表损坏时的提示只有两行套话，这里在括号里附上具体原因。

有意的不同：

- 计时不靠墙上的钟：动画按帧推进（约 50 步/秒），等待按 `Task.Delay`，所以没有原版在快机器上节奏漂移的问题。
- 关闭窗口就退出，相当于原版的 `SYSTEM`；`Q`、存档失败等程序自己结束的场合也一样。

## 验证情况

无窗口：Release 与 Debug 都能无警告编译；`Gorillas.Check` 在 150% DPI 下以 3 倍放大跑完首次会话，14 帧全部与模拟屏幕逐像素一致，两次投掷后的第一帧里投掷者与投掷前逐像素相同，动画约 45–50 步/秒；`Gorillas.Dump` 的两个脚本走完首次会话（完整对局到结算、片尾）和第二次会话（菜单、新建/改名/撤销/删除玩家、`Tab` 回跳、放弃比赛、旧式爆炸、滑动文字、损坏的联赛文件），画面逐张核对。

真实窗口在桌面上（从屏幕上抓取游戏窗口自己的矩形）：标题 → 说明 → 设置（新建两名玩家、选择、局数、重力）→ 片头卡片 → 两次投掷（香蕉击中楼房的爆炸、楼顶被炸掉一截），由投递给窗口的键盘消息（`WM_KEYDOWN`、`WM_CHAR`、`WM_SYSKEYDOWN`，也就是系统替按键生成的那几种）驱动走完。抓下来的画面缩回 640×350 后与检查工具的期望帧逐像素一致（设置各屏只差窗口圆角边框压进来的几个像素，标题和说明只差行进中的星号边框相位）；3 倍、全屏 6 倍、2 倍、1 倍下都是严格的整数倍放大，没有模糊或错位；`Alt+Enter` 进入无边框全屏（客户区 3840×2160）并能还原。声音开启时从进程外量音频峰值：确认玩家名后的提示音读自游戏自己的音频会话；片头卡片和爆炸处的声音按出现时刻与游戏对应，爆炸最响到满幅的 96%。更早还用听不见的 19 kHz 信号核对过缓冲区排队和 `PLAY` 前台/后台的返回时机。

上屏验证抓到过一个无窗口工具没发现的缺陷：`QbScreen` 的构造函数把空屏幕标成了“脏”，而那时还没有人订阅 `Changed`，于是游戏画第一笔时不再发事件，真实窗口从头到尾是黑的；检查工具当时每帧自己调用 `Present()`，把它盖住了。缺陷已修（构造时不置脏；视图挂上时若已有未呈现的内容就补一次呈现），检查工具也改成走和应用相同的事件路径。

上屏之后实际游玩时又发现一个缺陷：投掷后猩猩举起的那条手臂留在屏幕上，看起来像多了一只手。原因是 `PUT` 把贴图里的属性 0 当成了透明，而 QBasic 的 `PUT … PSET` 连 0 一起原样写入。已改成和 QBasic 一致，检查工具的 `A` 步骤加了对应的检查（把旧逻辑放回去时，它报出投掷者身上有 53 个像素与投掷前不同）。这次修正的其他可见效果也核对过：与同种子的旧结果逐帧比较，差别只在猩猩身上那块手臂，以及香蕉方块压到楼上时留下的缺口（现在是整个方块而不是香蕉的形状），后者原版也是如此。没有试过的只剩物理键盘：按键是以消息形式投递的。

还有一个是核对源码时发现的：`²` 和 `♦` 被编到同一个字体格子，后画的菱形盖住了上标 2，设置画面的 “Gravity in m/s²” 显示成 “m/s♦”。逐张看图时我把它当成了上标 2，没有看出来。已改（ASCII 以外的字符依次各占一个格子），检查工具启动时加了字体自检；把旧码位放回去时，它报出两个字符共用 144 号格子并以退出码 1 失败。原版和移植用到的全部非 ASCII 字符也对照过：移植用到的都在字体里，没有别的撞码。

## 许可证

本仓库的代码以 [MIT 许可证](LICENSE) 发布。

原版程序（© 1990 Microsoft Corp 和/或 IBM Corp）与 Deluxe 版扩充（© 1997–2007 Daniel Beardsmore）的源码不在本仓库里，版权归各自的权利人，可在[作者页面](https://telcontar.net/Misc/Gorillas/)获取。
