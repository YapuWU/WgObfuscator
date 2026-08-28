# WG Obfuscator — WireGuard UDP 混淆转发代理

一个用 **.NET 10** 编写的 UDP 转发/混淆服务，用于在两台机器之间对 WireGuard 流量做二次变换（混淆），以对抗基于特征/流量指纹的中间设备识别。

```
   A 节点 (WireGuard 客户端)                         B 节点 (WireGuard 服务端)
 ┌──────────────────────┐                        ┌──────────────────────┐
 │  WireGuard  (wg0)     │                        │   WireGuard (wg0)     │
 │      │  明文 UDP      │                        │        ▲  明文 UDP     │
 │      ▼                │        混淆后的 UDP      │        │              │
 │  Service1 (Client)    │ ─────────────────────► │   Service2 (Server)   │
 │  本项目 wgobfs        │ ◄───────────────────── │   本项目 wgobfs        │
 └──────────────────────┘        (公网传输)        └──────────────────────┘
```

- **A 节点**：IP/端口不固定，永远由 A 主动发起连接。上面跑 `Client` 模式。
- **B 节点**：固定公网 IP、固定端口。上面跑 `Server` 模式，**支持多客户端同时连接**。
- 数据流：`A 的 WireGuard → Service1（编码）→ 公网 → Service2（解码）→ B 的 WireGuard`，反向亦然。

> ⚠️ **混淆 ≠ 加密。** WireGuard 本身已经提供了机密性与认证，本项目只是把它那份已加密的流量再做一层可逆变换，改变其“外观”和长度特征。请务必继续妥善保管 WireGuard 密钥。

---

## 一、项目结构

```
WgObfuscator/
├── WgObfuscator.sln
├── global.json                     # 锁定 .NET 10 SDK
├── Directory.Build.props           # 公共编译属性（不设置 TargetFramework）
├── src/
│   ├── WgObfuscator.Core/          # 核心库：转发逻辑 + 混淆变换（跨平台）
│   │   ├── ProxyOptions.cs         # 配置模型
│   │   ├── UdpProxy.cs             # 入口：按模式选择转发器
│   │   ├── ClientForwarder.cs      # Client 模式（单对端中继）
│   │   ├── ServerForwarder.cs      # Server 模式（多客户端 NAT 式会话）
│   │   ├── SocketUtils.cs
│   │   └── Transforms/             # xor（默认）/ none 变换
│   ├── WgObfuscator.Daemon/        # 命令行 / systemd / Windows 服务宿主
│   │   ├── Program.cs              # 生成可执行文件 wgobfs
│   │   ├── ProxyHostedService.cs
│   │   └── appsettings.json
│   └── WgObfuscator.App/           # .NET MAUI Blazor Hybrid（Android 后台服务）
│       ├── Components/Pages/Home.razor   # 配置界面（支持多套配置切换）
│       ├── Services/               # 控制器 / 状态 / 设置持久化
│       └── Platforms/Android/      # 前台 Service、Manifest、权限
└── deploy/
    ├── wgobfs@.service             # systemd 模板单元（多实例）
    ├── config.server.json
    ├── config.client.json
    └── install-linux.sh            # 一键发布 + 安装脚本
```

---

## 二、混淆机制（`xor` 变换）

线格式：

```
[ nonce (8 字节，每包随机) ][ 密文 ]
密文 = keystream XOR ( padLen(1 字节) || pad(padLen 字节) || 原始 WireGuard 包 )
```

密钥流以计数器模式生成：

```
block_i = HMAC-SHA256( key , nonce || counter_i(小端 32 位) )
key     = SHA-256( 预共享密钥 PreSharedKey )
```

- 每包使用随机 nonce，因此**相同的 WireGuard 包每次上线字节都完全不同**，规避简单的签名/模式匹配。
- 可选随机填充（`MaxPadding`），进一步打乱包长分布。
- `none` 变换为纯透传，仅用于调试和测量原始吞吐。

### `simplexor` 变换（保持长度、自逆）

一种**不改变数据包长度**、且编码/解码为同一操作的轻量混淆：

1. 按“包长 + 预共享密钥”确定性地选出若干个**密钥位置**（数量随包长变化：`<16`→1 个，`<256`→2 个，`<1024`→3 个，更大→4 个）。
2. 这些密钥位置上的字节**保持不变**；其余每个字节用密钥位置字节派生出的掩码做 XOR（多个密钥位置时按位置轮流取用）。
3. 还原时在同样位置取同样的字节、对其余字节再 XOR 一次即复原——因为密钥字节自身没被改动，两端算出的掩码完全相同（XOR 自逆）。

特点与取舍：

- **开销为 0**，不改变包长，因此对 MTU 友好（无需像 `xor` 那样额外压低 MTU）。
- 无每包随机 nonce，因此**相同的输入包会产生相同的输出**——它是一个轻量的“结构打乱器”，强度弱于 `xor` 流密码。
- 预共享密钥**可选**：填了就用它派生密钥位置和掩码常量（keyed）；不填则用固定种子，两端仍然一致。
- 由于没有校验，解码永远认为数据有效（不做丢包判断）。

三种变换按需选择：追求更强抗指纹用 `xor`；追求零开销、对 MTU 敏感或低延迟场景用 `simplexor`；调试用 `none`。**两端选择的变换必须一致。**

**两端的 `PreSharedKey`、`Transform`、`MaxPadding` 语义必须匹配**（密钥必须相同）。

---

## 三、编译前置条件

- **.NET 10 SDK**：<https://dotnet.microsoft.com/download>
- 编译 Android APP 还需要 MAUI 工作负载：

```bash
dotnet workload install maui
# 或者仅安装 Android 相关：
dotnet workload install maui-android
```

> NuGet 包版本在各 csproj 中写为 `10.0.0`。若还原失败，请把它们改成 `dotnet` 实际可用的最新 10.x 版本（例如 `10.0.1`）。核心库只依赖 `Microsoft.Extensions.Logging.Abstractions`，守护进程依赖 `Microsoft.Extensions.Hosting[.Systemd|.WindowsServices]`。

---

## 四、Linux 部署（systemd）

### 4.1 一键安装

在 **B 节点（服务端）** 上：

```bash
cd deploy
sudo ./install-linux.sh server            # 默认 linux-x64；ARM 用 sudo ./install-linux.sh server linux-arm64
sudo nano /etc/wgobfs/server.json          # 填 PreSharedKey、端口等
sudo systemctl start wgobfs@server
systemctl status wgobfs@server
journalctl -u wgobfs@server -f
```

在 **A 节点（客户端，若也是 Linux）** 上：

```bash
cd deploy
sudo ./install-linux.sh client
sudo nano /etc/wgobfs/client.json          # RemoteAddress 填 B 的公网地址、RemotePort 填 B 的监听端口
sudo systemctl start wgobfs@client
```

脚本会：`dotnet publish` 自包含单文件 → 安装到 `/opt/wgobfs/wgobfs` → 安装模板单元 `wgobfs@.service` → 在 `/etc/wgobfs/` 放置示例配置并 `enable`。

### 4.2 多实例

模板单元 `wgobfs@.service` 中 `%i` 即实例名，对应 `/etc/wgobfs/<实例名>.json`：

```bash
sudo systemctl start wgobfs@server     # 读取 /etc/wgobfs/server.json
sudo systemctl start wgobfs@client     # 读取 /etc/wgobfs/client.json
```

单元使用 `Type=notify`（依赖 `.UseSystemd()` 的 sd_notify 支持），`DynamicUser=yes` 无特权运行，并通过 `AmbientCapabilities=CAP_NET_BIND_SERVICE` 允许绑定 443 等低端口。

### 4.3 手动运行（不装服务）

```bash
dotnet run --project src/WgObfuscator.Daemon -- \
  --mode Server --listen 0.0.0.0 --listen-port 443 \
  --remote 127.0.0.1 --remote-port 51820 --key "你的共享密钥"

# 或发布后直接跑：
/opt/wgobfs/wgobfs --config /etc/wgobfs/server.json
```

命令行参数会覆盖配置文件（优先级：命令行 > 环境变量 `WGOBFS_*` > `--config` 指定文件 > `appsettings.json`）。`wgobfs --help` 查看全部选项。

---

## 五、Android 部署（MAUI Blazor Hybrid）

### 5.1 构建 APK

```bash
dotnet build src/WgObfuscator.App/WgObfuscator.App.csproj -f net10.0-android -c Release

# 生成可安装/上架包：
dotnet publish src/WgObfuscator.App/WgObfuscator.App.csproj -f net10.0-android -c Release
# 产物 .apk / .aab 位于 bin/Release/net10.0-android/ 下
```

用 USB 调试直接部署到手机可在 Visual Studio / Rider 中选择 Android 设备运行。

### 5.2 使用

打开 App → 选择角色（手机端通常是 **Client**）→ 填写本地监听地址端口、远端 Service2 地址端口、混淆方式与预共享密钥 → 点击 **Start** 启动当前配置。服务以**前台 Service**运行（带常驻通知），息屏/切后台仍继续转发。

#### 多套配置（Profiles）

顶部的 **Profile** 区可以保存多套配置，每次只需选择一套即可启动，无需重新输入：

- **切换**：点 Profile 下拉框选择已保存的配置，下方表单会立即切换到该配置的内容。
- **新建**：点 **＋** 新建一套配置（自动命名 `Profile N`，可在 “Profile name” 里改名，例如 `Home VPS`、`公司出口`）。
- **删除**：点 **🗑** 删除当前配置（至少保留一套）。
- **保存**：所有改动（含改名、切换、启动）都会自动写入手机本地存储，重启 App 后仍在；App 还会记住你上次选择的那一套。
- **启动按钮**会显示当前选中的配置名（如 `Start "Home VPS"`），前台通知与状态栏也会标注正在运行的配置名，便于区分。

> 一次只运行一套配置：要切换到另一套，请先 **Stop**，再选择目标配置并 **Start**（运行中表单与 Profile 选择均为禁用状态）。旧版本的单套配置会在首次升级时自动迁移为名为 `Default` 的配置。

App 首次启动会在 Android 13+ 请求通知权限（前台服务通知所需）。

### 5.3 ⚠️ Android 关键注意：把本 App 排除出 WireGuard 隧道

如果手机上的 WireGuard 把**所有**流量都导入隧道（`AllowedIPs = 0.0.0.0/0, ::/0`），那么本 App 发往 Service2 的混淆流量也会被再次塞进隧道，形成死循环，无法连通。

**解决**：在官方 WireGuard Android 客户端里编辑该隧道 → **“排除的应用 / Excluded applications”** → 勾选本 App（`com.example.wgobfuscator`）。这样只有本 App 的流量直连公网，其余流量正常走隧道。

### 5.4 关于前台服务类型

`AndroidManifest.xml` 中使用了 `foregroundServiceType="specialUse"`（Android 14+ 对前台服务分类要求严格）。

- 若上架 Google Play，`specialUse` 需要在 Play Console 说明用途，否则可能被拒。
- 如遇构建或策略问题，可改用 `dataSync` 类型作为替代：把 Manifest 里的 `specialUse` 与对应 `<property>` 改成 `dataSync`，并把 `ForwarderService.cs` 中 `ForegroundService.TypeSpecialUse` 改为 `ForegroundService.TypeDataSync`，同时权限 `FOREGROUND_SERVICE_SPECIAL_USE` 换成 `FOREGROUND_SERVICE_DATA_SYNC`。
- 前台服务类型是**最可能需要按 Android 版本微调**的部分。

---

## 六、WireGuard 两端配置

关键点：**让 WireGuard 与本地的 wgobfs 对话，而不是直接与对端 WireGuard 对话。**

### 6.1 A 节点（客户端）WireGuard

`wgobfs` 以 Client 模式监听 `127.0.0.1:51820`，把流量混淆后发往 B 的 Service2。WireGuard 的 `Endpoint` 因此指向**本地的 wgobfs**：

```ini
[Interface]
PrivateKey = <A 的私钥>
Address    = 10.0.0.2/24
MTU        = 1380                      # 见第七节：为混淆开销留出余量

[Peer]
PublicKey  = <B 的公钥>
Endpoint   = 127.0.0.1:51820           # ← 指向本地 wgobfs，而非 B 的公网地址
AllowedIPs = 0.0.0.0/0, ::/0
PersistentKeepalive = 25
```

对应 A 上的 `wgobfs` 配置（`config.client.json`）：`ListenPort=51820`，`RemoteAddress=<B 公网>`，`RemotePort=<B 上 Service2 端口，如 443>`。

### 6.2 B 节点（服务端）WireGuard

`wgobfs` 以 Server 模式监听公网端口（如 `0.0.0.0:443`），解码后把流量转给**本地** WireGuard（如 `127.0.0.1:51820`）：

```ini
[Interface]
PrivateKey = <B 的私钥>
Address    = 10.0.0.1/24
ListenPort = 51820                     # 本地端口，只需 wgobfs 能连到
MTU        = 1380

[Peer]
PublicKey  = <A 的公钥>
AllowedIPs = 10.0.0.2/32
```

对应 B 上的 `wgobfs` 配置（`config.server.json`）：`ListenAddress=0.0.0.0`，`ListenPort=443`，`RemoteAddress=127.0.0.1`，`RemotePort=51820`。

**多客户端**：Server 模式对每个不同的远端来源地址自动建立独立会话，各自持有一个到本地 WireGuard 的专用 socket（NAT 式），因此 WireGuard 能把每个客户端识别为不同 peer 并正确回包。空闲会话按 `IdleTimeoutSeconds` 自动回收。

---

## 七、其他关键注意事项

1. **MTU 一定要调低。** 混淆会给每个包增加开销（nonce 8 字节 + padLen 1 字节 + 可选填充）。若不给 WireGuard 留余量，叠加后可能超过链路 MTU 导致分片或丢包。建议把两端 WireGuard 的 `MTU` 设为约 **1380**（若启用较大 `MaxPadding` 需再调低）。
2. **B 节点防火墙**放行 `wgobfs` 的监听 UDP 端口（如 443/udp）；WireGuard 的真实端口（51820）只需本机可达，**不必**对公网开放。
3. **两端 `PreSharedKey` 必须一致**，`Transform` 也需一致；不一致会导致解码失败、包被丢弃。
4. **混淆不是安全层**，请勿因此放松对 WireGuard 密钥的保护。
5. 低端口（<1024）绑定：systemd 单元已通过 `CAP_NET_BIND_SERVICE` 处理；手动运行则需相应权限或改用高端口。

---

## 八、手动连通性测试（不接 WireGuard）

先用 `none` 变换验证纯转发链路，再切到 `xor`。

在“服务端”一侧用 `socat`/`nc` 模拟 WireGuard 服务端（回显）：

```bash
# 终端 1：模拟 B 的 WireGuard，监听 51820 并回显
socat -v UDP-RECVFROM:51820,fork EXEC:'/bin/cat'

# 终端 2：启动 Server 模式 wgobfs（公网 443 → 本地 51820）
dotnet run --project src/WgObfuscator.Daemon -- \
  -m Server --listen 127.0.0.1 -l 443 --remote 127.0.0.1 -r 51820 -k test

# 终端 3：启动 Client 模式 wgobfs（本地 51820 → 443）
dotnet run --project src/WgObfuscator.Daemon -- \
  -m Client --listen 127.0.0.1 -l 51820 --remote 127.0.0.1 -r 443 -k test

# 终端 4：向 Client 的本地入口发数据，应能收到回显
echo "hello wireguard" | nc -u -w1 127.0.0.1 51820
```

链路：`nc → Client(51820) →编码→ Server(443) →解码→ socat(51820) →回显→` 原路返回。收到 `hello wireguard` 即表示双向转发与混淆/还原都正常。

---

## 九、配置项参考

| 键 | 说明 | 默认 |
|---|---|---|
| `Mode` | `Client`（A 侧）/ `Server`（B 侧） | `Client` |
| `ListenAddress` | 本地监听地址（Client 常为 127.0.0.1；Server 常为 0.0.0.0） | `127.0.0.1` |
| `ListenPort` | 本地监听端口 | `51820` |
| `RemoteAddress` | 转发目的地址（Client=Service2 公网；Server=本地 WireGuard） | — |
| `RemotePort` | 转发目的端口 | `51820` |
| `Transform` | `xor`（流密码）/ `simplexor`（保长自逆）/ `none` | `xor` |
| `PreSharedKey` | 预共享密钥，两端必须一致（`xor` 必填） | 空 |
| `MaxPadding` | 每包随机填充字节上限，0 关闭 | `0` |
| `IdleTimeoutSeconds` | Server 会话空闲回收超时 | `120` |
| `SessionSweepSeconds` | Server 回收扫描周期 | `15` |
| `SocketBufferSize` | 套接字收发缓冲区字节 | `1048576` |
| `MaxDatagramSize` | 单个（解码后）数据报最大字节 | `4096` |

命令行覆盖示例见 `wgobfs --help`。
