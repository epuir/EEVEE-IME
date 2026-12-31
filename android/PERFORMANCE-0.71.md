# 伊布 Android 0.71 性能实测

和 0.70.0-preview 相比，0.71 在桌面图标数据解析、生成断点和作品存档上用时更短。18 个图标持续运动时，应用进程每次请求的内存分配少了约 91%。两轮测试的窗口绘制 P95 都变长了，尚不能说整页帧率或流畅度有提升。

## 测试条件

本地 Android 14 模拟器，x86_64、4 个虚拟 CPU、1080 × 2400、420 dpi、60 Hz、SwiftShader。使用合成数据，不接入云端 AI，不计模型推理和网络时间。两轮分别在同一虚拟设备上交替比较 0.70.0 和 0.71.0 的预览构建。每一轮只比较同轮的数值，后台负载会影响结果。性能采集后还补了大项目的页面传递修复。下表不代表小米 14 真机的表现。

| 指标 | 第一轮 0.70 → 0.71 | 第二轮 0.70 → 0.71 |
| --- | ---: | ---: |
| 32 个图标的返回数据解析与应用，主线程 CPU | 76.76 → 5.98 微秒 | 140.28 → 8.37 微秒 |
| 每条图标返回数据的字符数 | 2938 → 1066 | 2938 → 1066 |
| 生成时保存一次断点，实际耗时 | 8.31 → 4.21 毫秒 | 12.30 → 8.17 毫秒 |
| 单次断点期间的 ART 分配量 | 3674112 → 188416 字节 | 3674112 → 188416 字节 |
| 存档写入并等待落盘 | 7.05 → 1.87 毫秒 | 9.35 → 5.23 毫秒 |
| 真实桌面每次请求的 ART 分配量 | 58397 → 5438 字节 | 58607 → 5393 字节 |
| 真实桌面每次请求的主线程 CPU | 769.8 → 734.2 微秒 | 1510.8 → 1578.9 微秒 |
| 真实桌面每秒发送的请求数 | 60.0 → 59.85 | 59.75 → 59.40 |
| 窗口绘制 P95 | 26.52 → 30.34 毫秒 | 31.16 → 34.41 毫秒 |

## 怎么读这些数据

- **图标解析**　主线程重复应用来自同一段脚本的两组图标变换。每组预热 3 批，采集 9 批，每批 96 次。每轮取 3 次独立运行的中位数。快约 13 至 17 倍只适用于这一步，未计入 JS 执行、跨进程传输和 GPU 绘制。
- **断点与存档**　源文件 208030 个字符，已接收前缀最终为 92704 个字符。每次追加一小段含中文和表情的文本，强制写入并验证可恢复。预热 3 次，测量 19 次，取中位数。小存档测试预先放入 8 个约 9.6 万字符的作品，预热 3 次，测量 15 次。表中为每轮 3 次独立运行的中位数。
- **持续动画**　WebView 计算 18 个真实图标的移动、缩放、旋转和透明度，原生窗口负责显示。每轮每个版本 6 个 4 秒采样窗口，表中为各窗口指标的中位数。P95 表示约 95% 的窗口绘制耗时不超过这个值。请求数不等于屏幕帧率，ART 分配量不包含独立 WebView 进程和 GPU。
- **作品库**　额外放入 36 份各 64512 字符的作品。首次整理列表，旧版一次测得 205 毫秒的线程 CPU，新版三次分别约 84、85、63 毫秒。已缓存后再次整理均在 1 毫秒内。这个测试也会查找末尾作品并验证滚动加载。样本少，仅供定位开销。

## 复测

真机可在作品预览或伊布桌面高级设置里点「性能实测」，连续操作 4 秒。尽量保持相同的桌面、图标数、分辨率、刷新率、温度和省电状态。至少测三轮，分别查看帧间隔和绘制耗时。点「让 AI 优化」只会准备一份可编辑的草稿。

开发者可在专用测试设备上安装待测预览包和同签名的测试 APK，运行以下离线用例。测试会创建临时作品并切换前台页面，请勿对个人资料运行。

~~~sh
adb -s "$serial" shell am instrument -w -r -e studioTest speed ime.eevee.test/ime.eevee.DeviceChecks
adb -s "$serial" shell am instrument -w -r -e studioTest draftSpeed ime.eevee.test/ime.eevee.DeviceChecks
adb -s "$serial" shell am instrument -w -r -e studioTest desktopSpeed ime.eevee.test/ime.eevee.DeviceChecks
adb -s "$serial" shell am instrument -w -r -e studioTest shelfSpeed ime.eevee.test/ime.eevee.DeviceChecks
~~~

对应测试可在 [SpeedChecks.java](app/src/androidTest/java/ime/eevee/SpeedChecks.java)、[DesktopSpeedChecks.java](app/src/androidTest/java/ime/eevee/DesktopSpeedChecks.java) 和 [LibrarySpeedChecks.java](app/src/androidTest/java/ime/eevee/LibrarySpeedChecks.java) 查看。大项目传递、启动检查、超时恢复、版本回滚和多任务并发分别使用 `large71`、`trial`、`trialEdge`、`perf71`、`jobs71`。
