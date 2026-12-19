# Minh Chung Oi report endpoint

AWS Lambda (.NET 10, arm64) nhận **báo lỗi (crash)** và **góp ý** từ app Minh Chứng Ơi rồi gửi sang bot Telegram. App gọi tới qua **Lambda Function URL**. Hạ tầng mô tả bằng **AWS SAM** (`template.yaml`), region `ap-southeast-1`.

```
App Minh Chứng Ơi ──POST /v1/reports──▶ Function URL ──▶ Lambda ──▶ Telegram Bot API ──▶ chat của bạn
                                                     │
                                                     └── đọc bot token từ SSM Parameter Store (SecureString)
```

## App tìm URL qua `api.json`

App **không ghi cứng** URL Function URL (URL ngẫu nhiên, đổi khi xoá/tạo lại stack hoặc đổi nền tảng). Trước khi gửi, app đọc `https://getfitpdf.pages.dev/api.json` (file `landing/api.json`, cache 5 phút):

```json
{ "reportsUrl": "https://….lambda-url.ap-southeast-1.on.aws/v1/reports" }
```

Không đọc được thì app dùng URL dự phòng ghi sẵn trong app. **URL endpoint đổi thì sửa `landing/api.json` rồi deploy landing**; mọi bản app đã cài đều tự theo. Giữ project Cloudflare Pages `getfitpdf` lâu dài, vì đây là địa chỉ duy nhất ghi cứng trong app.

## API

`POST <FunctionUrl>/v1/reports`, `Content-Type: application/json`, body tối đa 1 MB (giới hạn thật nằm ở từng trường bên dưới).

```json
{
  "kind": "crash",                 // "crash" | "feedback"
  "appVersion": "1.0.1",           // bắt buộc, ≤ 32 ký tự
  "os": "Windows 10.0.26100",      // tuỳ chọn, ≤ 100
  "arch": "x64",                   // tuỳ chọn, ≤ 16
  "message": "…",                  // bắt buộc với feedback, ≤ 3500
  "contact": "…",                  // tuỳ chọn, ≤ 200
  "log": "…"                       // bắt buộc với crash, ≤ 100 000 (log đã lọc bằng ErrorReportSanitizer)
}
```

| Mã | Ý nghĩa | App nên làm |
|---|---|---|
| 200 `{"ok":true}` | Đã tới Telegram | Xoá hoặc đánh dấu log đã gửi |
| 400 `{"ok":false,"error":"…"}` | Body sai (mã lỗi như `invalid_kind`, `missing_log`…) | Lỗi lập trình phía app, không thử lại |
| 413 | Body quá 1 MB | Cắt bớt log |
| 404 / 405 | Sai đường dẫn / không phải POST | — |
| 502 `forward_failed` | Không gửi được tới Telegram | Giữ log, hỏi gửi lại lần sau |

Crash được gửi thành **file `.txt`** kèm caption (log dài không bị cắt), góp ý được gửi thành tin nhắn thường.

**Quyền riêng tư:** function không log body, không đọc IP. Log group `/fitpdf/report-endpoint` chỉ giữ 14 ngày và chỉ chứa thông báo lỗi khi gửi Telegram thất bại.

## Chuẩn bị (một lần)

1. Cài công cụ:
   ```bash
   brew install aws-sam-cli
   ```
   ```bash
   dotnet tool install -g Amazon.Lambda.Tools
   ```
   `sam build` dùng `Amazon.Lambda.Tools` để đóng gói project .NET.
2. Tạo bot bằng **@BotFather** trên Telegram, lấy **bot token**. Nhắn cho bot một tin bất kỳ, rồi lấy **chat id** của bạn bằng cách mở `https://api.telegram.org/bot<TOKEN>/getUpdates` và tìm `"chat":{"id":…}`.
3. Lưu bot token vào SSM dạng SecureString (lệnh `read -s` để token không nằm trong lịch sử shell):
   ```bash
   read -s TG_TOKEN && aws ssm put-parameter --region ap-southeast-1 --name /fitpdf/telegram-bot-token --type SecureString --value "$TG_TOKEN" && unset TG_TOKEN
   ```

## Build và deploy

Chạy trong thư mục này (`report-endpoint/`):

```bash
sam build
```

```bash
sam deploy --guided --region ap-southeast-1
```

Lần đầu `--guided` sẽ hỏi:
- **Stack name:** `fitpdf-report-endpoint`
- **TelegramChatId:** chat id ở bước 2 (không phải bí mật)
- **TelegramTokenParameter:** để mặc định `/fitpdf/telegram-bot-token`
- **ReservedConcurrency:** để mặc định `2` (xem mục "Giới hạn chi phí")
- **"ReportFunction Function Url has no authentication. Is this okay?"** → `y` (app desktop không giữ được khoá AWS, URL phải công khai)
- **Save arguments to configuration file** → `y`, tạo `samconfig.toml` (không chứa token, commit được). Các lần sau chỉ cần `sam build && sam deploy`.

Sau khi deploy, mục **Outputs → ReportsUrl** là URL đầy đủ để app gọi.

## Thử

Trên máy (cần Docker; lệnh này gọi Telegram thật, nên tin nhắn sẽ tới chat của bạn):

```bash
sam local invoke ReportFunction -e events/feedback.json --parameter-overrides TelegramChatId=<CHAT_ID>
```

Sau khi deploy:

```bash
curl -i -X POST "<ReportsUrl>" -H "Content-Type: application/json" -d '{"kind":"feedback","appVersion":"1.0.1","message":"hello"}'
```

Nếu nhận **403 Forbidden**: Function URL công khai cần cả quyền `lambda:InvokeFunctionUrl` và `lambda:InvokeFunction`. SAM tự thêm cả hai (đã kiểm tra với SAM CLI tháng 12/2026). Kiểm tra bằng:

```bash
aws lambda get-policy --region ap-southeast-1 --function-name <tên function>
```

## Giới hạn chi phí

- **Function URL không có rate limit.** Trần duy nhất là `ReservedConcurrency` (mặc định 2 lần chạy song song). Ai spam thì request thừa bị trả 429, chi phí không tăng vọt.
- **Tài khoản AWS mới** thường chỉ có tổng concurrency là 10, khi đó AWS không cho đặt reserved concurrency và deploy sẽ báo lỗi. Gặp lỗi này thì deploy với `ReservedConcurrency=0` (bỏ trần), rồi xin tăng quota hoặc dựa vào budget bên dưới.
- Nên tạo một **AWS Budget** (ví dụ 1 USD/tháng, báo qua email) trong Billing console. Việc này làm một lần cho cả tài khoản nên không đưa vào template.

## Khi nào chuyển sang API Gateway HTTP API

Function URL được chọn vì đơn giản và miễn phí. Nên cân nhắc đặt **API Gateway HTTP API** phía trước khi gặp một trong các trường hợp sau:

- **Cần tên miền riêng** (ví dụ `https://api.<tên-miền>/v1/reports`). Function URL không gắn được tên miền, trừ khi thêm CloudFront. Có tên miền rồi thì sau này đổi nền tảng không phải phát hành lại app.
- **Bị spam:** HTTP API có throttling (request/giây, burst), mịn hơn reserved concurrency. Muốn giới hạn **theo IP** thì cần thêm AWS WAF (tốn phí hằng tháng) hoặc tự đếm bằng DynamoDB.
- **Có thêm endpoint khác** cần route, auth hoặc CORS riêng.

Code Lambda không phải sửa vì cả hai dùng chung payload format 2.0 (`APIGatewayHttpApiV2ProxyRequest`). Việc cần làm: thay `FunctionUrlConfig` bằng sự kiện `HttpApi` trong `template.yaml` và sửa `reportsUrl` trong `landing/api.json`. App không cần phát hành lại.
