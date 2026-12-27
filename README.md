# 感染迪娅（Infected Plasmidia）

《空洞骑士：丝之歌》的 Boss mod：把生质迪娅改成前作里被辐光感染的虫子。
改外观、吼叫和投技演出，加三个感染机制；她的血量上限、其他招式和你的存档不动。

*A Hollow Knight: Silksong mod (BepInEx 5) that turns Plasmidia into a boss infected by the Radiance: pustules, orange wings and eyes, the Radiance's screams, a grab cutscene where the Absolute Radiance unfolds from the sun, parasite balloons, infection fits and a sac that bursts instead of healing her. Install: unzip into `BepInEx/plugins/`.*

![原版和现在](docs/compare.jpg)

0.5.0 的投技演出（游戏里实拍）：

![投技：点、太阳、展翅、全屏白](docs/grab.jpg)

0.3.0 新加的画面：

![逐步恶化、针雨、死亡](docs/new.jpg)

## 安装

1. 装好 BepInEx 5.4。
2. 到 Releases 下载 `InfectedPlasmidia-x.y.z.zip`，解压后把 `InfectedPlasmidia` 文件夹放进 `BepInEx\plugins\`。

删掉这个文件夹就完全恢复，游戏文件没有改动。

## 外观

照前作的画法：身体保持原来的冷色，橙色只在翅膀、眼睛和脓包上，平时几乎不发光。

- **脓包**：前作的原图，挂在胸、腹、头上逐帧跟着走，左右不对称，会撑破轮廓。
- **翅膀、眼睛**：前作的桃橙配珊瑚红描边，翅膀上有脉络和小鼓包，眼睛没有高光。
- **逐步恶化**：开场只有两个小脓包，每发作一次多长一批（2 → 6 → 11 → 15 个），血量 30% 以后才是最重的样子。
- **抽搐**：平时偶尔抽一下，脓包一鼓一缩地呼吸。只动画面，判定不动。
- **死亡**：脓包一个个破掉，翅膀和眼睛熄灭，身体变回冷色，最后剩下的脓液一起炸出来，溅一地；掉下来的东西是橙的，最后那个球是一颗还在跳的大脓包。
- **投技演出**：整段换成前作无上辐光的登场。漆黑里一个点，胀成太阳，羽翼从太阳里展开，光圈放大，最后全屏白，照原版扣三滴血；大黄蜂是光球里的剪影，她自己不出现。用的是前作的原画，声音也是前作那几个。从抓住到放开约 4.6 秒，原版 5.3 秒。
- **光**：脚下和背后的大片光留冷色、压暗，护罩、俯冲、追踪弹炸开的光也压低，只有爆发的一瞬是亮的。
- **粒子、受击**：都换成感染的橙；挨打溅出感染液，平时身上往下滴。
- **名字**：出场标题显示「瘟疫迪娅」（繁体「瘟疫黛雅」），其他语言和图鉴里还是原名。
- **空气**：照前作被感染的十字路，房间里飘的蓝光点换成橙光点，背后多一层很淡的暗橙色烟。她爆开以后烟自己散掉。
- **不变的**：场景、水、浮台、落石、大黄蜂自己的特效。

## 吼叫

开场、第三阶段换成前作辐光的尖叫；抓住大黄蜂那段用辐光登场的整套声音。

## 机制

- **招式带脓**：她出水、俯冲入水时水面冒出夹着黑丝的脓柱（前作的），扎下来的针雨裹着夹黑丝的脓液，落点跟着一根矮脓柱；追踪弹炸开会溅脓液，有时留一滩，几秒后缩掉。都只是画面，没有判定。
- **寄生气球**：每隔一群追踪弹，有一颗换成气球。慢慢追着人飘，碰到掉一格血，一刀就破；最多同时三只，九秒后自己散掉。
- **发作**：血量过 75%、50%、30% 后，她下一次现身先发作一次：抽搐、脓包鼓起（约 0.9 秒的预兆），再向四周甩三轮脓液弹。脓液弹走抛物线，碰到掉一格血，落地就碎。发作时她能被打，也能被打晕。
- **脓囊**：她缩进护罩不再回血，改成憋一个脓囊：越憋越鼓，边鼓边漏脓液弹。五秒内打破，只溅一小圈，她还会晕 1.5 秒；没打破就整个炸开，甩三圈脓液弹，再下一阵脓液雨。

## 设置

`BepInEx\config\local.silksong.infectedplasmidia.cfg`：

| 项 | 默认 | 作用 |
|---|---|---|
| Enabled | true | 总开关，重启游戏后生效 |
| Drips | true | 身上滴感染液 |
| Spatter | true | 挨打溅感染液 |
| RadianceRoar | true | 吼叫换成辐光的 |
| ParasiteBalloons | true | 寄生气球 |
| InfectionFits | true | 换阶段时发作 |
| BurstingSac | true | 护罩改成憋爆的脓囊；关掉就是原版的回血护罩 |
| GooShots | true | 招式带脓：脓柱、溅开、留在地上的脓液 |
| InfectionSpreads | true | 感染逐步恶化；关掉就从头到尾都是最重的样子 |
| Twitches | true | 平时偶尔抽一下，脓包呼吸 |
| InfectedAir | true | 空气里飘橙光点和暗橙的烟；关掉就是原版的蓝光点 |
| RadianceGrab | true | 投技演出换成辐光展翅；关掉就是调暗过的原版演出 |

## 测试情况

0.3.0 在游戏 1.1.33502 上自动测过：四个血量阶段、抓取、死亡、离场再进场都正常，关掉三个新开关、和神居 mod（silksong-godhome 0.26.4）一起装也测过。0.4.0 加了感染的空气，四个血量阶段、抓取、死亡、离场再进场、关掉这个开关、和神居一起都重新测过。0.5.0 加了脓囊和新的投技演出，这些情况又都测了一遍，还测了连抓两次、演出放到一半暂停、游戏掉帧、只剩一格血时被抓死。都是自动打的，音量和难度手感没有真人试过。

已知情况：

- 掉血太快、直接越过 50% 那一档时，原版会跳过第三阶段，那次吼叫和发作也跟着少一次。
- 白屏淡出时背景会蓝一下，是原版这一战的调色造成的。
- 游戏更新后如果图集重排，日志会写 `NOT applied`，这时那张图保持原样。

## 从源码编译

需要 .NET SDK。把游戏 `Hollow Knight Silksong_Data\Managed` 里的这些 dll 复制到一个文件夹：

- `Assembly-CSharp.dll`
- `PlayMaker.dll`
- `TeamCherry.Localization.dll`
- `TeamCherry.TK2D.dll`
- `UnityEngine.UI.dll`

然后：

```
dotnet build src/InfectedPlasmidia -c Release -p:SilksongRefDir=<那个文件夹>
```

不写 `SilksongRefDir` 时，默认找仓库根目录下的 `refs`。

## 目录

- `src/`：插件源码。`DebugDrive.cs`、`SaveRedirect.cs` 是开发自测用的，没有对应的环境变量时不做任何事
- `textures/`：成品贴图。`*.bc7.gz` 是重新上色的图集，`fx.png` 是脓包、气球、脓液弹，`fx.txt` 是它们的位置和动画
- `textures/sunrise.webm`：投技演出的影片，用前作的原画合成
- `sounds/`：换上去的声音
- `tools/`：解包、上色、压缩用的 Python 脚本，用法写在每个文件开头

这一战有全屏调色，直接用前作的颜色会被压成红的，所以贴图按调色反算过（`tools/grade.py`）。

## 版权

爱好者作品，和 Team Cherry 无关。贴图和声音取自或改自《空洞骑士》和《空洞骑士：丝之歌》，版权归 Team Cherry，请勿商用。
