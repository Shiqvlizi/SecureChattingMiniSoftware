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
- 客户端只需要配置服务器地址和端口。
- 服务端提供注册接口：用户输入昵称和密码，服务端保存用户 ID 与密码哈希。
- 服务端提供登录接口：用户使用唯一 ID 和用户密码登录，返回会话 Token 和昵称。
- 服务端提供按唯一 ID 查询用户资料接口，用于添加好友。
- 登录后的主页面左侧是联系人列表，支持用好友唯一 ID 添加好友；右侧是选中好友后的聊天区。
- 客户端已接入 SignalR，消息会通过服务端按用户 ID 定向转发。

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

客户端中服务器地址填 `127.0.0.1`，端口填 `5080`。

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

6. **可选：端到端加密**
	- 如果希望服务器只能转发、不能阅读聊天内容，需要做端到端加密。
	- 服务器负责账号、在线状态、消息投递；消息正文由客户端用会话密钥加密。
	- 这比普通 TLS 聊天更复杂，建议在基础服务稳定后再做。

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

- 客户端：在 Avalonia 上重写认证页 + 联系人/聊天页，按 `View → ViewModel → Service/Context/Manager → Model` 的约定逐步抽 Service。
- 安全：完成 RSA + AES 混合加密（结题要求：抓包看不到明文），并切到 HTTPS / WSS。
- 数据：好友关系与聊天记录落库，支持离线消息；本地聊天记录加密保存。
- 服务端：把 `Program.cs` 拆成 `ChatHub` / `UserStore` / `PasswordHasher` / `Contracts`；正式配置用环境变量，仓库只提交示例配置。