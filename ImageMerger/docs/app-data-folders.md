# Thư mục dữ liệu của app đóng gói (ApplicationData)

Tóm tắt: app đóng gói MSIX được Windows cấp một thư mục dữ liệu riêng. API `Windows.Storage.ApplicationData` trỏ tới các thư mục con trong đó. Mỗi thư mục có quy tắc riêng về **ai được xoá** và **khi nào bị xoá**.

---

## 1. Của Windows, không phải của WinUI

- `ApplicationData` thuộc **app model của Windows cho app đóng gói** (có *package identity*). UWP, WinUI 3, hay Win32/WPF đóng gói MSIX đều dùng được.
- App **không đóng gói** (unpackaged) gọi `ApplicationData.Current` sẽ lỗi. Khi đó phải tự dùng `%LOCALAPPDATA%` hoặc `Path.GetTempPath()`.
- ImageMerger là app đóng gói (profile *Packaged*), nên dùng được.

## 2. Các thư mục

Gốc: `%LOCALAPPDATA%\Packages\<PackageFamilyName>\`

| API | Thư mục con | Dùng cho | Windows tự xoá? |
|---|---|---|---|
| `LocalFolder` | `LocalState` | Dữ liệu lâu dài: cấu hình, database | Không |
| `LocalCacheFolder` | `LocalCache` | Dữ liệu lâu dài nhưng mất cũng không sao (cache) | Không |
| `TemporaryFolder` | `TempState` | File tạm | **Có, bất cứ lúc nào** (Disk Cleanup, Storage Sense) |
| `RoamingFolder` | `RoamingState` | Ngày xưa đồng bộ giữa các máy; Windows 11 không còn đồng bộ | Không |
| `LocalSettings` | `Settings\settings.dat` | Key-value nhỏ (ví dụ nhớ tuỳ chọn xuất) | Không |

**Gỡ app** thì Windows xoá cả thư mục gốc. App đóng gói không để lại rác sau khi gỡ.

## 3. PackageFamilyName

`PackageFamilyName` = `Identity Name` trong `Package.appxmanifest` + `_` + mã băm tính từ `Publisher`.

ImageMerger (máy dev):

```
Identity Name : f8a5bc72-9172-4fdd-87f4-a6c680c9d987
Publisher     : CN=suikadev
Family name   : f8a5bc72-9172-4fdd-87f4-a6c680c9d987_cbbxt9nq62q8m
Thư mục gốc   : C:\Users\<user>\AppData\Local\Packages\f8a5bc72-9172-4fdd-87f4-a6c680c9d987_cbbxt9nq62q8m\
```

Đổi `Identity Name` hoặc `Publisher` thì family name đổi. Windows coi đó là app khác và **mất hết dữ liệu cũ** (xem Phase R trong `BUILD_PLAN.md`).

## 4. Tự kiểm tra

```powershell
# Tìm family name
(Get-AppxPackage -Name "f8a5bc72-9172-4fdd-87f4-a6c680c9d987").PackageFamilyName

# Mở thư mục dữ liệu
explorer "$env:LOCALAPPDATA\Packages\f8a5bc72-9172-4fdd-87f4-a6c680c9d987_cbbxt9nq62q8m"
```

Trong code:

```csharp
using Windows.Storage;

string temp  = ApplicationData.Current.TemporaryFolder.Path;   // ...\TempState
string cache = ApplicationData.Current.LocalCacheFolder.Path;  // ...\LocalCache
```

## 5. Chọn thư mục nào

- File tạm, app tự dọn được: `TemporaryFolder`. Đúng ý nghĩa, và nếu app dọn sót thì Windows còn dọn giúp.
- Mất file thì app hỏng nặng, khó làm lại: `LocalCacheFolder` và app **tự dọn**.
- Dữ liệu người dùng mong được giữ lại: `LocalFolder` hoặc `LocalSettings`.

Quy tắc chung: **thư mục nào Windows không tự xoá thì app phải tự dọn.** Với `TemporaryFolder`, tự dọn vẫn nên làm, vì Windows dọn lúc nào là không biết trước.

## 6. Áp dụng: ảnh nhận từ điện thoại (Phase P)

**Lưu ở:** `TempState\PhoneReceive\<GUID>\<tên file>`. Mỗi file một thư mục con, nên không trùng tên mà vẫn giữ tên gốc. Code: `ReceivedFileStore` (Core).

**Vì sao giữ `TemporaryFolder`, không đổi sang `LocalCacheFolder`:**
- Đây đúng là file tạm, không cần giữ lại.
- Rủi ro Windows dọn khi app đang mở là hiếm. Nếu xảy ra: thumbnail vẫn còn, chỉ xuất PDF báo lỗi; người dùng gửi lại ảnh là xong.
- Thêm một lớp an toàn cho dữ liệu cá nhân: app dọn sót thì Windows vẫn có thể dọn.

**App tự dọn ở 4 thời điểm:**

| Thời điểm | Xoá gì | Ghi chú |
|---|---|---|
| Khởi động app | Cả `PhoneReceive` | Lưới an toàn. Lúc này danh sách luôn trống. |
| Nút Xoá trên dòng | Thư mục của file đó | Chỉ khi file nằm trong `PhoneReceive` (`ReceivedFileStore.Contains`) |
| "Xoá tất cả…" | Thư mục của mọi file trong danh sách | Như trên |
| Tắt app (`Window.Closed`) | Cả `PhoneReceive` | Chạy trong hầu hết trường hợp; không chạy khi tắt bằng Task Manager hoặc mất điện |

**Lưu ý khi code:**
- Không xoá trong `Items.CollectionChanged`: kéo để đổi thứ tự cũng phát ra `Remove` rồi `Insert`.
- Xoá không được ném lỗi. File đang bị đọc (tạo thumbnail, ước tính) thì bỏ qua, lần dọn sau sẽ xoá.
- `ReceivedFileStore` chỉ xoá file có dạng `PhoneReceive\<thư mục con>\<file>`, nên không bao giờ đụng tới file người dùng thêm từ máy.
