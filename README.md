# SecureChattingMiniSoftware

一个基于 Avalonia / .NET 的聊天小软件（客户端正在从 WPF 迁移到 Avalonia 12，目标跨平台）。仓库采用客户端 + 服务端的单仓库结构，当前服务端已完成注册/登录/查资料接口与 SignalR 私聊转发。

如果你是第一次接手本项目，建议先阅读：[`docs/project-reading-guide.md`](docs/project-reading-guide.md)。该文档按阅读顺序讲解了项目结构、MVVM 依赖关系、客户端/服务端职责、注册登录流程、好友添加流程和 SignalR 私聊完整数据流。

动手改代码前，请先读 [`AGENTS.md`](AGENTS.md)：里面写明了本项目的架构约定（MVVM + CommunityToolkit.Mvvm、`View → ViewModel → Service/Context/Manager → Model` 的单向依赖、依赖注入、微充血 Model、不要过度设计）、已知技术债清单、WPF → Avalonia 迁移清单和 Git 提交规范。

## 项目结构

```text
src/
	SecureChattingMiniSoftware.Client/   # Avalonia 桌面客户端（跨平台）
	SecureChattingMiniSoftware.Server/   # ASP.NET Core 服务端
```

> 客户端正在重写为 Avalonia。原来的 WPF 实现完整保留在 `legacy-wpf` 分支，需要对照旧代码或临时回退时切过去看。

这是推荐做法：**一个 Git 仓库存放两个项目**。客户端和服务端强相关、需要一起演进时，用一个仓库更方便。后续如果服务端变成独立产品、需要单独部署权限或单独团队维护，再拆成两个仓库。

## 当前功能

- 客户端启动后先进入独立认证页。
- 认证页可切换“登录”和“注册”：注册只填昵称和密码，登录只填唯一 ID 和密码。
- 客户端只需要配置服务器地址、端口和协议（http / https）。
- 服务端提供注册接口：用户输入昵称和密码，服务端保存用户 ID 与密码哈希，并返回 **10 位数字**的唯一 ID（历史十六进制 ID 的账号仍可正常登录）。
- 服务端提供登录接口：用户使用唯一 ID 和用户密码登录，返回会话 Token 和昵称。
- 服务端提供按唯一 ID 查询用户资料接口，用于添加好友。
- 登录后的主页面左侧是联系人列表：用对方唯一 ID **先搜索、确认是谁之后再点“添加”**发好友申请（搜不到会明确提示），对方同意后双向成为好友；也可以拒绝，被拒后可以再次申请。
- 聊天输入框：**Enter 直接发送，Shift+Enter 换行**（多行消息用 Shift+Enter）。
- **忘了唯一 ID**：登录页点“忘了唯一 ID？按昵称找回来”，输入昵称会列出候选账号，点一条自动把 ID 填进登录框。
- **复制自己的 ID**：登录后点联系人区顶部的「复制」按钮，唯一 ID 直接进剪贴板，方便发给别人来加你。
- **退出登录**：联系人区顶部有「退出」按钮，退出后回到登录页（ID 自动填好），本机密钥会被立即锁定释放。
- **删除好友**要先点“确定删除”二次确认，删除是双向的：联系人**仍留在列表里**，第二行变成“已不是好友，发消息会被拒绝”；此时双方发的消息都会被服务端拒绝，气泡左侧出现红色感叹号（类似 QQ/微信），重新搜索添加并同意后恢复正常。
- 好友申请被对方拒绝时，申请人会立刻收到提示（“xxx 拒绝了你的好友申请”），不会一直停在等待状态。
- 好友关系保存在服务端（`data/friends.json`，申请在 `data/friend-requests.json`），重新登录后联系人还在；好友或申请有变化时会**实时推送到客户端**，不用手动刷新。
- 联系人行会显示**未读消息数**，打开该会话即清零。
- 聊天记录保存在客户端本机，用登录密码派生的 AES-256-GCM 密钥加密（`%LOCALAPPDATA%\SecureChattingMiniSoftware\history`）。
- RSA 私钥用同一套方式**加密落盘**（`...\identity`）随账号复用，所以客户端重启后仍能解开自己的消息。
- 支持**离线消息**：对方不在线时，服务端把密文信封暂存起来，等对方下次登录连上后自动补投（服务端依然看不到明文）。
- 客户端已接入 SignalR，消息会通过服务端按用户 ID 定向转发。
- 私聊正文做了**端到端加密**：客户端用 AES-256-GCM 加密正文，用接收方的 RSA-2048 公钥（OAEP-SHA256）包裹一次性会话密钥，服务端只转发密文，看不到聊天内容。
- 基础防护：会话 Token 走 `Authorization: Bearer` 头（不进 URL/日志）、12 小时过期；注册/登录按来源 IP 每分钟最多 30 次；同一账号连续失败 5 次锁定 5 分钟；单条消息明文上限 4000 字，服务端会拒绝超长或畸形的加密信封；**发消息按账号限流（10 秒内最多 20 条）**，超了界面会显示失败原因。
- 同一个账号只保留最新一次登录：在别处重新登录后，旧窗口再发消息会提示“登录状态已失效，请重新登录”，不会静默丢消息。

## 本地运行

服务端：

```powershell
dotnet run --project src/SecureChattingMiniSoftware.Server/SecureChattingMiniSoftware.Server.csproj --urls http://127.0.0.1:5080
# 或者：
.\run-server.ps1
```

客户端：

```powershell
dotnet run --project src/SecureChattingMiniSoftware.Client/SecureChattingMiniSoftware.Client.csproj
# 或者：
.\run-client.ps1
```

客户端中服务器地址填 `127.0.0.1`，端口填 `5080`，协议选 `http`。

想走 HTTPS（客户端协议选 `https`，端口 `5443`）的话，先信任本地开发证书，再让服务端同时监听两个地址：

```powershell
dotnet dev-certs https --trust
dotnet run --project src/SecureChattingMiniSoftware.Server/SecureChattingMiniSoftware.Server.csproj --urls "http://127.0.0.1:5080;https://localhost:5443"
```

注意 https 必须用 `localhost` 访问（开发证书的 CN 是 localhost，用 `127.0.0.1` 会证书名称不匹配）。

## 本机双客户端测试

1. 打开第一个终端，运行服务端：`.\run-server.ps1`
2. 打开第二个终端，运行客户端 A：`.\run-client.ps1`
3. 打开第三个终端，运行客户端 B：`.\run-client.ps1`
4. 分别注册两个用户，保存各自唯一 ID。
5. 两个客户端分别用自己的唯一 ID 登录。
6. 在客户端 A 左侧用客户端 B 的唯一 ID 添加好友。
7. 在客户端 B 左侧用客户端 A 的唯一 ID 添加好友。
8. 选择好友后发送消息。

服务端会在 `src/SecureChattingMiniSoftware.Server/data/users.json` 生成本地用户数据，该文件已被 `.gitignore` 忽略。

## 服务器密钥/密码如何避免开源泄露

开源客户端不应内置任何服务器密钥、数据库密码或长期有效的管理令牌。只要密钥写进客户端或仓库，就默认已经泄露。建议采用以下方案：

你现在的“服主只告诉别人服务器地址和端口”的设计适合小圈子私服。真正的服务器安全不能依赖隐藏地址，而要依赖用户账号密码、TLS、防火墙、限流、日志审计和服务端权限隔离。

1. **密钥只放服务端环境**
	- 使用服务器环境变量、Secret Manager、Docker Secret、Kubernetes Secret 或云厂商 Key Vault。
	- 仓库只提交 `appsettings.example.json` 这类示例配置，不提交真实配置。

2. **客户端不保存服务器主密钥**
	- 客户端只保存服务器地址、端口和用户自己的登录凭据。
	- 客户端不要持有数据库密码、签发 JWT 的私钥、TLS 私钥或管理员 Token。

3. **通信链路使用 TLS**
	- 正式上线时使用 HTTPS / WSS / TLS TCP。
	- 服务端证书私钥只在服务器上，客户端只验证证书链或证书指纹。

4. **用户认证和授权**
	- 用户通过账号密码、邮箱验证码、OAuth 或设备码登录。
	- 服务端签发短期访问令牌和可撤销刷新令牌。
	- 服务端校验每条连接和每次发消息的权限。

5. **保护服务器自身**
	- 不把聊天服务直接授予系统高权限账号。
	- 使用防火墙只开放必要端口。
	- 对连接数、消息频率、消息大小做限制。
	- 记录安全日志，但不要记录明文密码或令牌。

6. **端到端加密（已实现）**
	- 正文由客户端加密，服务端只负责转发密文，因此服务器管理员也读不到聊天内容。
	- 具体做法：每条消息随机生成一把 AES-256-GCM 会话密钥加密正文，再用接收方的 RSA-2048 公钥（OAEP-SHA256）把这把密钥包起来一起发送；接收方用自己的私钥解出会话密钥再解正文。
	- 客户端私钥只存在于进程内存，不落盘、不上传；登录后只把公钥交给服务端供他人取用。
	- 仍然存在的限制（结题材料里要如实写）：谁发给谁、昵称、时间等元数据是明文；没有前向保密；私钥退出即销毁（重启后旧密文解不开，所以暂无离线消息）；链路默认仍是 http/ws，公网部署必须改成 https/wss；没有公钥指纹校验，理论上仍依赖服务端不作恶。

## 推荐架构

```mermaid
flowchart LR
	 ClientA[客户端 A] -->|TLS / WebSocket| Server[聊天服务器]
	 ClientB[客户端 B] -->|TLS / WebSocket| Server
	 Server --> Auth[认证服务]
	 Server --> Store[(消息/用户数据库)]
	 Server --> Secrets[环境变量或 Key Vault]
```

## 下一步建议

- 传输安全：公网部署时同时监听 HTTPS，客户端协议选 `https`；补服务端日志审计与脱敏（目前几乎不记业务日志）。
- 密码学：公钥做指纹/二维码校验（防服务端替换公钥）；要做离线消息，得先把 RSA 私钥改成“随账号加密持久化”。
- 数据：换成 SQLite / PostgreSQL，支持离线消息拉取、消息多端同步与群聊。
- 服务端：配置外置（环境变量 / `appsettings.example.json`），补部署说明与基础监控。