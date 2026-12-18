

| Phase | Nội dung | Ước tính | Mốc |
|---|---|---|---|
| 6 | Dự đoán dung lượng | 8–12h | Nền tảng cho Phase T |
| T | Dung lượng mục tiêu (mặc định ≤ 20 MB, tự chọn mức nén) | 8–14h | **Selling point** |
| 7 | Định dạng khó: HEIC, PDF đầu vào | 6–10h | |
| 8 | Trau chuốt và đóng gói | 8–15h | **v1.0** |
| — | **Tổng** | **khoảng 48–81h** | |
| R | Đổi tên: hiển thị "FitPDF" cho mọi ngôn ngữ (đã chốt), tên trong code (lên plan sau) | 1–4h | |
| C | Tách nghiệp vụ ra thư viện `ImageMerger.Core` (làm dần, xen kẽ Phase 7–8) | 4–8h | |
| P | Nhận ảnh từ iPhone qua Wi-Fi (Safari + mã QR) | 10–16h | |
| E | Báo lỗi (crash) và góp ý từ người dùng | 8–14h | Đã lên Store (1.0.1) mà chưa có, nên làm sớm |
| W | Bản web cho điện thoại (**đang cân nhắc, chưa làm**) | — | |



## Phase 6 — Dự đoán dung lượng (selling point) ⭐
- [x] `ISizeEstimator` và `SampleSizeEstimator` theo thuật toán ở `CLAUDE.md` mục 3.2.
- [x] Cache bản mẫu thu nhỏ (cạnh dài khoảng 512 px) cho mỗi ảnh. Tạo lại khi danh sách ảnh thay đổi.
- [x] `ExportViewModel.EstimatedSizeText`, ví dụ `≈ 4.2 MB`. Hiện `ProgressRing` nhỏ trong lúc tính.
- [x] **Debounce 300 ms** khi đổi slider hoặc preset. Huỷ lần tính trước bằng `CancellationToken`.
- [x] Sau khi xuất: hiện **dung lượng thật** bên cạnh dung lượng ước tính trong `InfoBar`.
- [x] Ghi log (Debug output) các cặp ước tính/thực tế, kèm giá trị "k gợi ý" cho hệ số hiệu chỉnh.
- [ ] Thử với khoảng 5 bộ ảnh **thật** khác nhau để chọn **hệ số hiệu chỉnh** (`SampleSizeEstimator.ScaleExponent`, đang là giá trị tạm 0.1).
- [ ] (Khuyến khích) Viết unit test cho `SampleSizeEstimator` trong một project test riêng. *(Chuyển sang Phase C, bước C5.)*

**Xong khi:** sai số ≤ ±20%, ước tính 20 ảnh mất dưới 1 giây, kéo slider không gây giật UI.

> **Đo thử (ảnh tổng hợp, 20 ảnh 4032×3024):** lần đầu (tạo bản mẫu) 0,67 s, đổi quality 0,07 s, đổi chiều rộng ≈ 0 s.
> Sai số chưa đạt: ảnh tổng hợp có nhiễu cho ra khoảng −46%. Ảnh nhiễu không giống ảnh thật, nên phải đo lại bằng ảnh thật.

---

## Phase T — Dung lượng mục tiêu (selling point) ⭐

**Bối cảnh:** xem `CLAUDE.md` mục 3.0. Người dùng là người trung niên, không cần hiểu quality hay chiều rộng. Họ chỉ cần file **lọt qua giới hạn của cổng nộp**.

**Học được:** tìm kiếm nhị phân trên kết quả ước tính, `Expander`, thiết kế UX cho người không rành công nghệ.

**Điều kiện trước:** Phase 6 phải chọn xong hệ số hiệu chỉnh bằng ảnh thật. Ước tính sai thì app chọn sai mức nén.

### Hành vi (đã chốt)
- Giới hạn mặc định **≤ 20 MB**. Người dùng chỉnh được.
- Khi thêm, xoá ảnh, đổi khoảng trang PDF hoặc đổi giới hạn, app **tự chọn mức nén** để file ≤ giới hạn với chất lượng cao nhất có thể. Không cần nén thì giữ mức cao nhất.
- Preset và slider hiện tại chuyển vào phần **Tuỳ chỉnh nâng cao**.

> **Trạng thái:** đã code xong và đang chạy trong bản Store. Thang mức nén và hệ số hiệu chỉnh vẫn là **giá trị tạm**, chưa đo bằng ảnh thật, nên chưa đạt "Xong khi" bên dưới.

### Thiết kế (đã làm theo, các bậc của thang vẫn tạm)
1. **Thang mức nén** thay cho chỉ chỉnh quality: một danh sách các bậc `(quality, chiều rộng tối đa)`, xếp từ nét nhất đến nhẹ nhất. Ví dụ: `(95, gốc) → (85, gốc) → (85, 2560) → (80, 2048) → (75, 1600) → (70, 1280) → (65, 1024)`.
   - Lý do: với giấy tờ có chữ, quality quá thấp làm chữ bị nhoè và có vệt khối JPEG, còn giảm độ phân giải vừa phải vẫn đọc được. Phối hợp cả hai thì chữ giữ được rõ lâu hơn.
   - Dung lượng giảm dần theo bậc, nên **tìm nhị phân** trên thang (khoảng 3 lần ước tính). Đo ở Phase 6 cho thấy mỗi lần ước tính mất khoảng 0,07 s, đủ nhanh.
   - Các bậc cụ thể cần thí nghiệm với ảnh giấy tờ thật.
2. **Biên an toàn:** ước tính có sai số (chỉ tiêu ±20%), nên đặt mục tiêu khoảng **85–90% giới hạn**. Ví dụ giới hạn 20 MB thì nhắm ≤ 17–18 MB.
3. **Đảm bảo sau khi xuất:** đo dung lượng thật. Nếu vượt giới hạn, tự xuất lại ở bậc thấp hơn (tối đa vài lần) rồi báo cho người dùng biết.
4. **Cách tính MB:** dùng `1 MB = 1.000.000 byte` khi so với giới hạn. Con số này nhỏ hơn `1024 × 1024`, nên file an toàn với cả những cổng tính theo cách còn lại.
5. **Không đạt được giới hạn:** ví dụ riêng phần trang PDF giữ nguyên đã vượt giới hạn, hoặc bậc thấp nhất vẫn vượt. Báo rõ lý do bằng lời dễ hiểu, gợi ý bỏ bớt ảnh hoặc trang. Không tự giảm chất lượng xuống mức không đọc được.
6. **Hiển thị:** kiểu `≈ 14,2 MB / 20 MB ✓`, kèm mô tả chất lượng bằng chữ (ví dụ "Rất nét", "Nét", "Đủ đọc") thay cho con số quality.
7. **Chọn giới hạn:** nút chọn nhanh **5 / 10 / 15 / 20 MB** và "Khác…" (ô nhập số, tối đa 1000 MB).

### Đã chốt
- [ ] Các bậc của thang mức nén: đang dùng đúng thang ví dụ ở mục 1 (`CompressionLadder`), **chưa thí nghiệm** với ảnh giấy tờ thật.
- [x] Chỉnh tay ở phần nâng cao thì chuyển sang **chế độ Tự chỉnh**: tắt tự động, vẫn cảnh báo "Vượt giới hạn" khi ước tính vượt, có nút quay lại chế độ tự động.
- [x] Nút chọn nhanh 5 / 10 / 15 / 20 MB + "Khác…". Chất lượng bằng chữ: "Rất nét" / "Nét" / "Đủ đọc" (`QualityGrade`).
- [x] Nhớ giới hạn lần trước (`SettingsService`, `LocalSettings`). Chế độ tự chỉnh và mức nén không nhớ: mỗi lần mở app quay về tự động.

### Task
- [x] Logic chọn bậc nén theo giới hạn, nằm trong Core (`TargetSizeSolver`, `CompressionLadder`), biên an toàn 90%.
- [x] UI chọn giới hạn ở thanh đáy, mặc định 20 MB (`SizeMeter`).
- [x] Chuyển preset và slider vào `Expander` "Tuỳ chỉnh nâng cao".
- [x] Tự tính lại khi danh sách hoặc giới hạn thay đổi (debounce và huỷ lần tính trước như Phase 6).
- [x] Kiểm tra dung lượng thật sau khi xuất, tự xuất lại ở bậc nhẹ hơn nếu vượt (tối đa 3 lần), vẫn vượt thì báo bằng `InfoBar`.
- [x] Thông báo khi không thể đạt giới hạn ("N trang không vừa …"), kèm nút chọn giới hạn lớn hơn kế tiếp.
- [ ] Unit test cho `TargetSizeSolver` (dùng `ISizeEstimator` giả), làm cùng C5.

**Xong khi:** với khoảng 5 bộ ảnh thật và các giới hạn 5 / 10 / 20 MB, file xuất ra **luôn ≤ giới hạn**. Bậc được chọn không thấp hơn bậc tốt nhất có thể quá 1 bậc (so với cách thử xuất từng bậc).

---

## Phase 7 — Định dạng khó: HEIC, PDF đầu vào

**Học được:** `Windows.Data.Pdf`, xử lý lỗi theo từng file.

- [ ] Thêm `.webp .heic .heif` vào bộ lọc picker và vào xử lý kéo thả (Magick.NET đọc trực tiếp).
  - [x] `.heic .heif` đã thêm vào `SupportedFormats` (làm sớm cho Phase P: ảnh HEIC gửi qua "Chọn tệp" trên iPhone). Magick.NET bản NuGet **đọc** được HEIC nhưng **không ghi** được, nên không tự tạo ảnh mẫu được. ⚠️ Chưa test với ảnh HEIC thật (thumbnail, xoay EXIF, ước tính, xuất PDF).
  - [x] `.webp`: thêm vào `SupportedFormats` (picker, kéo thả, nhận từ điện thoại đều dùng danh sách này). WebP động chỉ lấy khung đầu. ⚠️ Chưa chạy thử trong app.
- [x] **PDF đầu vào, Bước 1: merge giữ nguyên trang** (đã chốt). Dùng **PdfPig** (Apache 2.0) ghi toàn bộ file PDF đầu ra và gỡ `JpegPdfWriter`.
  - Mỗi file PDF là **một item đã thu gọn** trong danh sách: thumbnail trang 1 (render bằng `Windows.Data.Pdf`), dòng phụ dạng `PDF · 20 trang · 1.2 MB`. Item di chuyển và xoá như một khối.
  - Xuất: trang PDF được **chép nguyên** (giữ chữ, bôi đen được), không nén. Ảnh vẫn nén JPEG như trước.
  - Ước tính dung lượng: item PDF tính bằng dung lượng file gốc, không đổi theo mức nén.
  - Ghi file: chỉ gọi `PdfDocumentBuilder.Dispose()`, **không gọi `Build()`**. `Build()` đọc lại toàn bộ file vào `byte[]`: đo thử file 153 MB thì RAM lên đỉnh 679 MB, còn chỉ `Dispose()` thì đứng yên khoảng 31 MB.
- [x] **PDF đầu vào: chọn trang bằng ô nhập khoảng trang** (đã chốt, thay cho Bước 2 cũ). Đã chạy thử bằng tay và commit.
  - Mỗi item PDF có ô "Trang" ở dòng phụ, cú pháp giống hộp thoại In: `1-3`, `1, 2, 5`, `1-3, 7`. Để trống = tất cả. Placeholder: `Tất cả (vd: 1-3, 5)`.
  - **Quy tắc: xuất đúng những gì gõ, theo đúng thứ tự gõ.** `5, 1-3` → trang 5, 1, 2, 3. `1, 1` → trang 1 hai lần. Không loại trùng, không sắp xếp lại: đơn giản nhất cả về code lẫn cách giải thích. Gõ nhầm thì người dùng thấy ngay qua cột vị trí và tổng số trang.
  - Ô nhập **không** đặt ở cột vị trí (`1–8`): cột đó là vị trí trong file xuất, còn ô nhập là trang của file nguồn. Cột vị trí tự cập nhật theo số trang đã chọn.
  - Kiểm tra input, báo lỗi tại chỗ bằng dòng chữ đỏ (giống ô "Tên file"), không dùng dialog: chỉ nhận số, dấu phẩy, `-`/`–`, khoảng trắng; số trong 1..số trang của file; khoảng `a-b` cần a ≤ b. Còn item nhập sai thì nút Xuất PDF bị tắt. PDF chưa đọc xong thì ô nhập bị khoá.
  - Phân tích cú pháp ở `Helpers/PageRangeParser.cs` (thuần C#, không phụ thuộc WinUI).
  - Ước tính dung lượng ≈ dung lượng file × số trang chọn / tổng số trang (gần đúng, vì font và tài nguyên dùng chung giữa các trang).
- [ ] *(Stretch, chỉ làm nếu cần)* **Bước 2 cũ: mở rộng item PDF ra danh sách trang** (`Expander`), xoá và sắp xếp từng trang có thumbnail. Ô nhập khoảng trang đã làm được xoá, sắp xếp và lấy một đoạn; Bước 2 chỉ thêm việc **nhìn thấy** trang. Đây là phần UI khó nhất (ListView kéo thả lồng trong ListView kéo thả), nên chỉ làm nếu dùng thực tế mà hay phải mở file ra để tra số trang. Phương án nhẹ hơn: tooltip xem trước trang.
- *(Ngoài phạm vi)* **Tách một file thành nhiều file.** Khi cần thì dùng trình duyệt (In → chọn trang → Lưu dưới dạng PDF) hoặc PDFsam Basic. Nếu sau này cần thường xuyên, ý tưởng là chèn "vạch cắt" giữa các item, mỗi đoạn xuất thành một file riêng (`ten_1.pdf`, `ten_2.pdf`…).
- [ ] **Nén ảnh nhúng trong PDF đầu vào (giữ chữ và lớp OCR)**: đã code và commit (Mức 2 bên dưới), ⚠️ **chưa thử đủ các loại PDF** trong danh sách kiểm tra.
  > **Đã chốt:** làm thẳng **Mức 2**, bỏ qua Mức 1 (phân loại trang). Lý do: với trang scan, nén lại ảnh nhúng giảm dung lượng gần bằng render lại trang, mà vẫn giữ chữ, link và lớp OCR. Render trang thành ảnh (mất OCR) chỉ còn là phương án dự phòng, chưa làm (xem việc tiếp theo bên dưới).
  >
  > **Thư viện:** vẫn **PdfPig**, không thêm thư viện. PdfPig ghi từng object ngay khi chép trang, và mọi stream đều đi qua `TokenWriter.WriteStream` (`protected virtual`). `ImageReplacingTokenWriter` override hàm này để thay stream ảnh bằng bản đã nén. Hook không biết stream thuộc object nào ở file nguồn, nên ảnh được khớp bằng **SHA-256 của nội dung stream**. *Đã cân nhắc PDFsharp và bỏ:* bản 6.5.0 trở đi là AGPL (bắt buộc nạp license khi chạy), bản MIT cuối (6.2.4) không còn cập nhật, và PDFsharp nạp cả file vào RAM.
  >
  > **Cách làm:**
  > - `PdfImageCatalog` duyệt cây trang và `/Resources` (cả tài nguyên kế thừa và Form XObject lồng nhau), **không gọi `GetPage`** (vì `GetPage` parse cả chữ, chậm). Kết quả: danh sách ảnh nén được theo từng trang.
  > - Chỉ nén ảnh: 8 bit, xám hoặc RGB (Device, Cal, ICC có N = 1 hoặc 3), mã hoá DCT (JPEG) hoặc lossless (Flate/LZW/RunLength/không nén, predictor PNG), từ 20 KB trở lên. **Giữ nguyên:** ảnh có mask/SMask, `/Decode` không mặc định, CMYK, Indexed, JBIG2, CCITT, JPX, ảnh 1 bit.
  > - Nén lại bằng Magick.NET với đúng quality và chiều rộng tối đa của bậc nén. **Chỉ thay nếu nhỏ hơn rõ rệt:** JPEG gốc phải còn ≤ 90%, ảnh lossless phải còn ≤ 50% (để ảnh chụp màn hình, sơ đồ không bị nhoè chữ). Số kênh màu (xám hay RGB) đọc từ chính file JPEG, vì ImageMagick tự ghi JPEG xám khi ảnh trông xám.
  > - **Bậc nét nhất (quality ≥ 95, không giới hạn chiều rộng) không đụng vào PDF** (`ExportOptions.RecompressesPdfImages`): file đã vừa giới hạn thì trang PDF giữ nguyên từng byte.
  > - Ảnh lỗi hoặc lạ thì chép nguyên, không làm hỏng cả lần xuất.
  > - Ước tính: mỗi ảnh nhúng có bản mẫu 512 px như ảnh thường (ảnh xám giữ 1 kênh). Phần còn lại của PDF = `(dung lượng file − tổng ảnh nén được) / số trang`, chia đều cho các trang đã chọn. Lần đầu tính một PDF lớn sẽ lâu hơn (phải giải mã ảnh mẫu), các lần sau dùng cache.
  >
  > **Cần kiểm tra khi chạy thử:**
  > - [x] Build được.
  > - [ ] PDF scan màu, scan xám, scan có OCR (bôi đen được sau khi nén), file Word có ảnh, file chữ thuần (dung lượng gần như không đổi), PDF có ảnh trong suốt (logo PNG).
  > - [ ] Mở file xuất bằng Edge, Acrobat Reader và trình xem của cổng nộp: ảnh đúng màu, không bị đảo màu hay lệch.
  > - [ ] Sai số ước tính với PDF scan; log `[PdfImages]` và `[SizeEstimate]` trong cửa sổ Output.
  > - [ ] Thời gian ước tính lần đầu với PDF scan 50–100 trang.
  >
  > **Việc tiếp theo (chưa làm):** nếu nén ảnh nhúng ở bậc thấp nhất vẫn vượt giới hạn, đề xuất render trang thành ảnh (mất lớp OCR), kèm lời giải thích để người dùng tự chọn.
- [x] File hỏng hoặc không đọc được: bỏ qua, gom lỗi lại và hiện một `InfoBar` tổng hợp, không dừng cả lô.
  - Đọc thumbnail lỗi thì tự gỡ item khỏi danh sách (không để tới lúc xuất mới hỏng cả file PDF). File bị xoá hoặc hỏng *sau khi* thêm: `PdfExporter` báo lỗi tiếng Việt kèm tên file. ⚠️ Chưa chạy thử trong app.
- [ ] Thử với ảnh HEIC từ iPhone và ảnh chụp dọc để kiểm tra xoay EXIF.

**Xong khi:** trộn lẫn PNG, HEIC và một file PDF 5 trang trong cùng danh sách và xuất ra đúng.

---

## Phase 8 — Trau chuốt và đóng gói (v1.0)

- [x] Nhớ giới hạn dung lượng lần trước (`ApplicationData.Current.LocalSettings`), xem Phase S.
- [x] Thư mục lưu: bấm "Xuất PDF" thì lưu thẳng, không mở hộp thoại Save. ComboBox "Lưu vào thư mục" nhớ 5 thư mục gần nhất (mặc định Downloads), nút "Chọn thư mục khác…" mở `FolderPicker`. Trùng tên thì tự thêm " (2)", không bao giờ ghi đè.
- [ ] Phím tắt (`KeyboardAccelerator`): `Ctrl+E` xuất đã có; còn thiếu `Ctrl+O` thêm ảnh, `Delete` xoá.
- [x] Theme Sáng/Tối theo hệ thống, bảng màu riêng (`Theme/MinhChungOi.Theme.xaml`).
- [ ] Kiểm tra với 50+ ảnh: RAM, tốc độ, ListView cuộn mượt.
- [x] Đặt icon app (`Assets/AppIcon.svg` và các ảnh logo) và tên hiển thị trong `Package.appxmanifest`.
- [x] Dọn manifest: đã bỏ `systemAIModels` và `Windows.Universal`.
- [ ] Đóng gói MSIX và cài thử trên một máy sạch (Windows Sandbox), bằng tài khoản không phải admin: kiểm tra luôn luật tường lửa (Phase P).
- [x] Bắt lỗi toàn cục: xem Phase E1.

### Phát hành lên Microsoft Store (đã chọn Store, không làm `.msi`)
> Lý do: Store ký số giúp (không bị SmartScreen cảnh báo), tự cập nhật, tự cài Windows App Runtime. `.msi` cần chuyển sang unpackaged (mất `ApplicationData`, `LocalSettings`) và cần mua chứng chỉ ký code.

- [x] Đăng ký tài khoản Partner Center, giữ tên "Minh Chứng Ơi", Associate app với Store (thay `Identity Name` và `Publisher`; chưa phát hành nên đổi được).
- [x] Privacy policy (bắt buộc vì có nhận file qua LAN và gửi báo lỗi, xem Phase E), host ở trang tĩnh.
- [x] Ảnh chụp màn hình, mô tả (ghi rõ "công cụ miễn phí, không phải dịch vụ nhà nước"), xếp hạng độ tuổi, lý do dùng `runFullTrust`.
- [x] Kiến trúc phát hành: x64 và ARM64.

**Xong khi:** cài được app trên máy sạch, dùng trọn luồng thêm → sắp xếp → chọn mức nén → xuất mà không có lỗi.

---

## Phase R — Đổi tên

### R1. Đổi tên hiển thị thành "Minh Chứng Ơi" (đã thay bằng R4)
- [x] `Package.appxmanifest`: `<DisplayName>` (dòng 20) và `uap:VisualElements DisplayName` (dòng 42).
- [x] `MainWindow.xaml`: `Title` của `Window` và `TitleBar`.
- [x] **Không đổi `Identity Name`** trong manifest. Đổi nó thì Windows coi là một app khác, bản cài cũ không được cập nhật và mất `LocalSettings`.
- [ ] Tagline: chưa chốt, các gợi ý ghi ở `CLAUDE.md` mục 1.

**Xong khi:** Start menu, thanh tiêu đề và taskbar đều hiện "Minh Chứng Ơi".

### R4. Dùng "FitPDF" cho mọi ngôn ngữ (đã chốt)
- Windows chọn tên app theo danh sách ngôn ngữ ưu tiên, không theo vùng hay thị trường. Đã thử trên 3 máy: Windows tiếng Anh luôn hiện FitPDF, trong khi app mặc định mở bằng tiếng Việt và hiện "Minh Chứng Ơi". Tìm "minh chứng" trong Start menu không ra app.
- [x] `vi-VN/Resources.resw`: `AppDisplayName`, `AppTitleBar.Title`, `Phone_HelpAntivirusBold.Text` đổi thành FitPDF.
- [x] Trang upload trên điện thoại, landing page, `PRIVACY.md`.
- [ ] Partner Center: đổi tên trang Store tiếng Việt sang FitPDF, đưa chất Việt vào mô tả và tagline. "Minh Chứng Ơi" vẫn giữ là tên đã đăng ký.
- [ ] Cài lại app trên máy thử: Start menu, taskbar, thanh tiêu đề đều hiện FitPDF.
- [ ] Cập nhật ảnh chụp màn hình (landing, Store) nếu còn hiện tên cũ.

### R3. Tên tiếng Anh "FitPDF" (đã chốt)
- Người nước ngoài khó đọc và nhớ "Minh Chứng Ơi". Bản tiếng Anh dùng **FitPDF**: nhấn vào điểm mạnh là file vừa giới hạn dung lượng.
- [x] Đặt tên FitPDF trên Partner Center 
- [x] Manifest dùng `ms-resource:AppDisplayName`; thanh tiêu đề (`x:Uid="AppTitleBar"`), tiêu đề cửa sổ (code-behind), header trang upload đều lấy tên theo ngôn ngữ.
- [x] Partner Center: thêm trang Store **English (United States)** với tên FitPDF, gửi bản cập nhật.
- [x] Cài thử: Start menu và taskbar hiện đúng tên theo ngôn ngữ.

### R2. Đổi tên trong code sang tên tiếng Anh (lên plan sau)
- [x] Chọn tên tiếng Anh.
- Phạm vi dự kiến: tên thư mục, `.slnx`, `.csproj`, `RootNamespace`, namespace trong toàn bộ `.cs`/`.xaml`, `docfx.json`, tên repo.
- ⚠️ **Liên quan Phase C:** làm R2 trước C1 thì `ImageMerger.Core` được tạo với tên mới ngay từ đầu. Làm sau thì phải đổi tên cả project Core.

---

## Phase C — Tách nghiệp vụ ra thư viện `ImageMerger.Core`

**Học được:** class library, project reference, package đi theo project reference (transitive), `.slnx` nhiều project, unit test.

**Vì sao làm, kể cả khi chưa có bản web:**
- Compiler tự kiểm tra quy tắc "Service không tham chiếu WinUI" (`CLAUDE.md` mục 6). Core là `net10.0` thuần nên không `using` được WinUI hay WinRT.
- Unit test chạy bằng project `net10.0` thường, không cần target Windows hay chạy packaged.
- Bản web (Phase W), CLI hoặc công cụ đo đạc sau này chỉ cần tham chiếu Core.

**Cách làm:** mỗi bước là **một commit nhỏ, build được, chạy được**. Chủ yếu là di chuyển file, không sửa logic. Làm xen kẽ với Phase 7–8 được.

**Quyết định đã chốt:**
- Tên project: `ImageMerger.Core`, đặt cạnh project app trong thư mục `ImageMerger/` và cùng `ImageMerger.slnx`.
- TFM: `net10.0`. Bật `Nullable`, `ImplicitUsings`, `GenerateDocumentationFile` giống app. Platform `AnyCPU` (app vẫn x86/x64/ARM64).
- **Giữ nguyên namespace** khi chuyển file (`ImageMerger.Models`, `ImageMerger.Services...`, `ImageMerger.Helpers`), để ViewModel và View không phải sửa `using`. Đổi namespace (nếu muốn) làm task riêng sau.
- Package `Magick.NET-Q8-AnyCPU` và `PdfPig` chuyển sang Core. App nhận lại qua project reference.

### Các bước

> **Trạng thái:** C1–C4 đã code xong và build được (`dotnet build ImageMerger.slnx`). Đã kiểm tra: Core không còn `using` Windows/WinUI; console `net10.0` riêng gọi Core tạo được thumbnail, ước tính và xuất PDF 8 trang. Đã chạy thử app bằng tay và commit.

- [x] **C1. Tạo project rỗng.** Tạo `ImageMerger.Core.csproj`, thêm vào `ImageMerger.slnx`, cho app tham chiếu Core. Chuyển hai package Magick.NET và PdfPig sang Core. Thêm `ImageMerger.Core.dll` vào `docfx.json`.
  - [x] DLL native `Magick.Native-Q8-x64.dll` vẫn được copy vào output của app (Debug x64).
  - [x] Chạy app, thêm ảnh và PDF, xuất thử một PDF.
  - [x] Kiểm tra bản publish Release, vì app bật `PublishTrimmed` (trimming chỉ chạy lúc publish).
    - [x] Publish Release x64 và tạo MSIX được, không có cảnh báo trim (`IL2xxx`). Gói MSIX 52,8 MB.
    - [x] Cài bản đã trim và chạy thử đủ luồng (thêm ảnh + PDF, ước tính, xuất, nhận từ điện thoại).
    - [x] Sửa cảnh báo `CsWinRT1032` ở `ImageItemViewModel.GetSources()` (collection expression trả về `IEnumerable`, không an toàn khi trim).
- [x] **C2. Chuyển code thuần C#** (không dùng thư viện ngoài): `Models/*`, `Helpers/NaturalStringComparer.cs`, `Helpers/PageRangeParser.cs`, `Helpers/FileSizeFormatter.cs`, `Services/SupportedFormats.cs`.
- [x] **C3. Chuyển các service dùng Magick.NET / PdfPig:** `Services/ImageHeader.cs`, `Services/MagickSetup.cs`, `Services/Export/*`, `Services/Compression/*`.
- [x] **C4. Tách đôi `ThumbnailService`** (đây là file duy nhất trong Services vừa có phần thuần vừa có phần Windows):
  - `CreateThumbnail` (Magick.NET) và `ThumbnailResult` chuyển sang Core.
  - `CreatePdfThumbnailAsync` (dùng `Windows.Data.Pdf`) và `PdfThumbnailResult` ở lại app, thành class riêng `PdfThumbnailService`.
  - Cập nhật `MainWindow.xaml.cs`, `MainViewModel`, `ImageItemViewModel.LoadThumbnailAsync` để nhận hai service.
  - Chưa tạo interface cho phần render PDF. Chỉ thêm khi bản web thật sự cần (lúc đó mới biết web render PDF bằng gì).
- [ ] **C5. Project test `ImageMerger.Core.Tests`** (`net10.0`). ⏸️ *Chờ duyệt package test framework (xUnit hoặc MSTest).*
  - Test trước những phần dễ và đáng test: `PageRangeParser`, `NaturalStringComparer`, `FileSizeFormatter`.
  - Sau đó: `SampleSizeEstimator` với vài ảnh trong `testdata/`, kiểm tra sai số ≤ ±20% (gộp task test ở Phase 6).
- [x] **C6. Cập nhật tài liệu:** cây thư mục (`CLAUDE.md` mục 6), tech stack (mục 4), lệnh build (mục 9).
  - [ ] Thêm lệnh chạy test vào mục 9 sau khi làm C5.

**Ở lại project app (không chuyển):** `Views/*`, `ViewModels/*`, `Helpers/BindableBase.cs`, `Helpers/RelayCommand.cs` (chỉ có ích cho MVVM/XAML, Blazor hay React không dùng), `Helpers/XamlFunctions.cs`, `Services/FilePickerService.cs` + `IFilePickerService.cs`, `PdfThumbnailService`.

**Chưa làm ở phase này (tránh thiết kế trước khi biết yêu cầu):**
- Đổi API từ đường dẫn file (`string path`) sang `Stream`. Web sẽ cần, nhưng chỉ làm khi bắt đầu Phase W.
- Tạo interface cho từng service chỉ để "sau này thay được".

**Xong khi:** solution có 2–3 project, build sạch. App chạy đủ luồng thêm ảnh + PDF → ước tính → xuất PDF như trước khi tách. Core không có `using` nào tới `Microsoft.UI`, `Microsoft.Windows` hay `Windows.*`.

---

## Phase P — Nhận ảnh từ iPhone qua Wi-Fi

**Bối cảnh:** người dùng thường chụp giấy tờ bằng iPhone, rồi phải tìm cách chép ảnh sang PC. Phase này cho iPhone gửi ảnh thẳng vào app: trên PC bấm "Nhận từ điện thoại", iPhone quét mã QR bằng Camera, Safari mở trang upload, chọn ảnh hoặc **chụp ngay**. Ảnh hiện lên danh sách trên PC.

**Học được:** Kestrel (ASP.NET Core) chạy bên trong app desktop, minimal API, đọc request body theo stream, `EmbeddedResource`, hiển thị ảnh PNG từ `byte[]` trong WinUI, khai báo firewall trong MSIX.

**Giả định:** iPhone và PC **chung một mạng Wi-Fi**. Không hỗ trợ trường hợp khác mạng.

### Quyết định đã chốt
- **Không dùng WebRTC** (đã xem `fileway`). WebRTC cần signaling server, STUN và một web app host trên internet. Như vậy là tốn tiền server, và ảnh giấy tờ cá nhân phải đi qua dịch vụ bên ngoài. Hai máy chung Wi-Fi thì HTTP trong mạng LAN là đủ.
- **Không làm app iOS.** Dùng Safari, không cần App Store hay tài khoản Apple Developer.
- **Server nằm trong app**, không tách thành exe riêng như `phone2pc`, để người dùng không phải cài thêm gì. Dùng lại các bài học trong `D:\source\phone2pc\PLAN.md` (làm sạch tên file, ghi `.part`, token, các bẫy mạng).
- **Thư viện (đã duyệt):**
  - **Kestrel**, khai báo bằng `<FrameworkReference Include="Microsoft.AspNetCore.App" />`. Đây là một phần của .NET, không phải gói NuGet.
  - **QRCoder** (MIT) để tạo mã QR.
  - Không dùng `HttpListener`: muốn lắng nghe trên IP LAN thì nó cần quyền admin (`netsh http add urlacl`).
- **Trang upload:** một file `index.html` có CSS inline và **JavaScript thuần**, nhúng vào app bằng `EmbeddedResource`. Không dùng HTMX: trang chỉ có một màn hình, còn phần khó (gửi từng file, hiện tiến độ, gửi lại khi lỗi) vẫn phải tự viết JS. Xem lại HTMX nếu sau này trang trên điện thoại có nhiều chức năng hơn.
- **Server bật khi mở dialog lần đầu, chạy tới khi tắt app** hoặc người dùng bấm **"Dừng nhận"**. Lý do: use case "nhớ ra còn thiếu ảnh", người dùng mở lại trang trên điện thoại là gửi thêm được, không phải làm gì trên PC. Bù lại: thanh công cụ luôn có **chỉ báo "● Đang nhận"** (menu: "Hiện mã QR", "Dừng nhận"). Token và cổng giữ nguyên tới khi tắt app. Máy đổi mạng (IP khác) thì mở lại dialog sẽ bật lại server trên IP mới.
- **Dialog tự đóng khi nhận được ảnh đầu tiên**, để người dùng thấy ảnh hiện dần trong danh sách. Mỗi đợt ảnh tới hiện **InfoBar** "Đã nhận N ảnh từ điện thoại" (cộng dồn khi InfoBar còn mở). Không dùng toast hệ thống.
- **Hiện tên mạng** máy tính đang dùng trong dialog, bằng `ConnectionProfile.ProfileName` (WinRT). Không dùng `netsh wlan`/API WLAN vì từ Windows 11 24H2 chúng cần quyền Vị trí (đã thử: `netsh` bị chặn, `ProfileName` đọc được).

### Kiến trúc
```
PC: FitPDF
 ├─ Dialog "Nhận từ điện thoại": mã QR + số file đã nhận
 ├─ PhoneReceiveServer (Kestrel, chỉ chạy khi dialog mở)
 │    GET  /?t=<token>   → index.html (nhúng sẵn)
 │    POST /upload       → stream từng file vào thư mục tạm của app
 └─ Nhận xong mỗi file → MainViewModel.AddFiles([path]) qua DispatcherQueue
        ▲ Wi-Fi (HTTP + token)
iPhone: Camera quét QR → Safari → "Chụp ảnh" / "Chọn ảnh" → tự gửi
```
- `PhoneReceiveServer` không phụ thuộc WinUI nên đặt ở `ImageMerger.Core` (`Services/PhoneReceive/`). Dialog, QR và việc gọi `AddFiles` nằm ở project app.

### Thí nghiệm (rủi ro chưa chắc)
> Server tối thiểu (P1) là công cụ để làm thí nghiệm HEIC và firewall, nên P1 được code trước.

- [ ] **Firewall:** máy dev đang để Wi-Fi ở profile **Public**, nên đây cũng là dịp thử trường hợp xấu nhất. app là full-trust (`runFullTrust`), nên lần đầu lắng nghe trên LAN Windows có thể hiện cảnh báo tường lửa. Người dùng bấm "Cancel" là hỏng tính năng. Thử khai báo luật bằng extension `desktop2:FirewallRules` trong `Package.appxmanifest` (chưa kiểm chứng), xem cài MSIX xong có còn hiện cảnh báo không.
  > **Lỗi thật (bản 1.0.1.0):** trên máy người dùng khác, điện thoại chỉ hiện trang trắng vì tường lửa chặn. Máy dev chạy được là nhờ luật Allow tạo từ những lần bấm "Allow" trước đó (mỗi bản MSIX cài vào thư mục mới nên mỗi bản cập nhật lại hỏi lần nữa). Theo tài liệu Microsoft: bấm Cancel hoặc tài khoản không phải admin thì Windows tạo luật **Block**, còn tắt thông báo thì bị chặn mà không có hộp thoại.
  > **Đã làm:** thêm `desktop2:FirewallRules` (inbound TCP, `Profile="all"`, không ghi cổng) vào `Package/Extensions` (đặt ở `Application/Extensions` thì đăng ký gói báo lỗi 0x80080204). **Cần thử:** cài MSIX trên máy sạch (hoặc Windows Sandbox) bằng tài khoản không phải admin, kiểm tra không hiện cảnh báo, có luật trong `Get-NetFirewallRule`, và điện thoại mở được trang.
- [x] **HEIC:** chọn ảnh trong Thư viện ảnh qua Safari với `accept="image/*"`, kiểm tra iOS gửi JPEG hay HEIC. Nếu là HEIC thì phải làm phần HEIC của Phase 7 trước.
  > **Kết quả:** chọn 7 ảnh HEIC từ "Thư viện ảnh" thì iOS tự chuyển sang **JPEG** (đuôi `.jpeg`) trước khi gửi. Không cần Phase 7 cho Phase P. Chưa thử đường "Chọn tệp" (app Tệp): đường này có thể gửi nguyên file HEIC.
- [x] **Trimming:** app bật `PublishTrimmed`. Bản trim đã cài và nhận từ điện thoại được (xem Phase C, bước C1). Chưa đo dung lượng gói MSIX tăng thêm bao nhiêu.

### Task
**P1. Server tối thiểu**
> **Trạng thái:** P1 đã code xong, build được. Đã test server bằng console riêng (GET trang, upload, token sai → 401, tên file độc hại, tắt rồi bật lại thì URL giữ nguyên và token cũ vẫn dùng được). Đã chạy trong app và thử với iPhone thật (xem P3). ⚠️ **Chưa commit.**

- [x] `PhoneReceiveServer` (`ImageMerger.Core/Services/PhoneReceive/`): khởi động và dừng Kestrel trên IP LAN. Lần đầu để hệ điều hành chọn cổng, các lần sau dùng lại cổng đó. Dùng `CreateSlimBuilder` và handler kiểu `RequestDelegate` để không cần reflection khi trim.
- [x] `LanAddress`: tìm đúng IP Wi-Fi/Ethernet: card đang chạy và có gateway (loại được card ảo Hyper-V/WSL và Tailscale), ưu tiên Wi-Fi, bỏ địa chỉ 169.254.x.x.
- [x] `POST /upload?t=…&name=…`: mỗi request một file, **body là nội dung file** (không dùng multipart, đơn giản hơn mà vẫn stream được), chép theo stream xuống đĩa.
- [x] Phát sự kiện `FileReceived(path)` sau khi ghi xong. `PhoneReceiveViewModel` chuyển về UI thread bằng `DispatcherQueue.TryEnqueue` rồi gọi `AddFiles`.

**P2. An toàn**
- [x] Token ngẫu nhiên (16 byte) trong URL. Request sai token trả 401 kèm câu "quét lại mã QR".
- [x] **Token và cổng giữ nguyên trong một phiên app** (đổi khi tắt app). Lý do: người dùng lỡ đóng dialog rồi mở lại thì trang đang mở trên Safari vẫn dùng tiếp được (bấm "Gửi lại"), không phải quét lại QR. Server vẫn chỉ chạy khi dialog mở. Nếu cổng cũ bị chiếm thì lấy cổng mới.
- [x] **Ước tính dung lượng một lần sau mỗi đợt ảnh** (đợt kết thúc khi 3 giây không có ảnh mới; `ExportViewModel.PauseEstimates/ResumeEstimates`). Lý do: ảnh tới cách nhau vài giây, lâu hơn debounce 300 ms, nên mỗi ảnh lại huỷ lần tính trước để tính lại từ đầu (tốn CPU, và khi debug VS dừng ở `OperationCanceledException` mỗi ảnh).
- [x] Giới hạn 200 MB mỗi file (`MaxRequestBodySize`, quá thì Kestrel trả 413). Đuôi file không có trong `SupportedFormats`: server trả **415** ngay, trang trên iPhone hiện "Định dạng không hỗ trợ" (không có nút Gửi lại).
- [x] Mỗi file một thư mục con tên GUID trong `ApplicationData.TemporaryFolder\PhoneReceive`, tên file gốc qua `FileNameSanitizer` (bỏ thư mục, ký tự cấm, tên `CON`/`NUL`…, giới hạn 100 ký tự). Không trùng tên mà vẫn hiển thị được tên gốc.
- [x] ~~Ghi vào `.part` rồi đổi tên~~: không cần, vì chỉ báo `FileReceived` sau khi ghi xong. Upload hỏng thì xoá thư mục của file đó.
- [x] Dọn file tạm bằng `ReceivedFileStore` (Core), vẫn ở `TemporaryFolder` (đã cân nhắc `LocalCacheFolder`, xem `docs/app-data-folders.md`). Xoá khi: **khởi động app** (cả thư mục), **xoá một dòng**, **"Xoá tất cả…"**, **tắt app** (`Window.Closed`, chạy khi có thể). Chỉ xoá file nằm trong `PhoneReceive\<GUID>\`, file bị khoá thì bỏ qua.

**P3. UI**
- [x] Nút "Từ điện thoại" cạnh "Thêm ảnh". `PhoneReceiveDialog` (ContentDialog): mã QR (QRCoder → PNG → `BitmapFactory`), hướng dẫn, địa chỉ (copy được), số ảnh đã nhận, InfoBar khi lỗi. Server bật ở `Opened`, tắt ở `Closed`.
- [x] `index.html` trên iPhone: nút to, tiếng Việt, gửi lần lượt từng file, thanh tiến độ (`XMLHttpRequest.upload.onprogress`), báo "Đã gửi ✓", file lỗi có nút gửi lại. `accept="image/*,application/pdf"`: vẫn một nút, menu iOS như cũ, PDF chọn qua "Chọn tệp".
- [x] Thử trên iPhone thật: quét QR, "Thư viện ảnh" (7 ảnh), "Chụp ảnh", khoá màn hình giữa lúc gửi (vẫn gửi tiếp) đều chạy. Thoát Safari giữa lúc gửi thì dừng gửi (chấp nhận được).
- [x] Thử lại với hành vi mới: dialog tự đóng ở ảnh đầu tiên, InfoBar đếm số ảnh, gửi thêm sau khi dialog đã đóng, "Dừng nhận" rồi gửi (phải báo lỗi) rồi "Hiện mã QR" và bấm "Gửi lại", tên mạng hiện đúng trong dialog (bản packaged).
- [ ] Câu báo lỗi "Mất kết nối" trên trang iPhone đang nhắc mở lại "Từ điện thoại"; với hành vi mới, nguyên nhân hay gặp là đã bấm "Dừng nhận" hoặc đã tắt app. Xem lại câu chữ.
- [x] Nhận PDF qua "Chọn tệp" (đã chốt). HEIC gửi qua "Chọn tệp": hỗ trợ thật bằng Magick.NET (hướng A, xem Phase 7). InfoBar đếm riêng: "Đã nhận N ảnh, M file PDF từ điện thoại".
- [ ] Thử trên iPhone: "Chọn tệp" chọn được PDF; "Thư viện ảnh" **vẫn** tự chuyển HEIC sang JPEG khi `accept` có thêm `application/pdf` (chưa chắc); file HEIC từ app Tệp vào được danh sách.

**P4. Lỗi mạng hay gặp**
- [x] Hiện hướng dẫn dễ hiểu khi iPhone không kết nối được. Nguyên nhân hay gặp: Wi-Fi đặt profile **Public**, router bật **AP isolation**, mạng khách ở cơ quan.
  - Server phát `PageServed` khi điện thoại mở trang: dialog hiện "Điện thoại đã kết nối". Sau 20 giây chưa có điện thoại nào mở trang thì hiện danh sách kiểm tra (Wi-Fi/4G, quét bằng Camera thay vì Zalo, mạng khách, tường lửa của phần mềm diệt virus).
  - [ ] Thử trên máy thật: InfoBar "đã kết nối" hiện khi quét QR; danh sách kiểm tra hiện khi điện thoại không vào được.
- [ ] Đường dự phòng khi mạng LAN không dùng được (mạng khách, AP isolation, tường lửa của phần mềm khác): gửi qua VPS, mã hoá đầu cuối (khoá nằm sau `#` trong URL). Cần lên plan riêng và chốt lại quyết định "không dùng dịch vụ bên ngoài" ở trên.
- [x] Cập nhật `CLAUDE.md` mục 4 (tech stack) và mục 6 (cây thư mục).

**Xong khi:** trên iPhone thật cùng Wi-Fi, quét QR, chụp 3 ảnh và chọn thêm 5 ảnh từ Thư viện; cả 8 ảnh hiện trong danh sách trên PC, xuất PDF được. Sau khi dialog tự đóng, điện thoại vẫn gửi thêm được bằng trang cũ. Bấm "Dừng nhận" hoặc tắt app thì không gửi được nữa (tắt app thì link cũ hết hiệu lực hẳn). Bản cài MSIX không hiện cảnh báo tường lửa, hoặc nếu có thì đã có hướng dẫn trong app.

---

## Phase E — Báo lỗi (crash) và góp ý từ người dùng

**Bối cảnh:** app đã lên máy người dùng thì log chỉ nằm trên máy họ, tác giả không biết app crash ra sao. Chi tiết thiết kế, quyền riêng tư và so sánh nền tảng: `ImageMerger/docs/crash-report-feedback.md`.

**Học được:** `Application.UnhandledException`, `HttpClient` + `System.Text.Json` source generator (an toàn khi trim), thiết kế endpoint công khai, quyền riêng tư (Nghị định 13/2023).

### Quyết định đã chốt
- **Báo cáo lỗi của Store** (Partner Center → Health) dùng sẵn, không cần code.
- **Người dùng chủ động gửi**: không gửi ngầm. Dialog hiện nguyên văn nội dung sẽ gửi, người dùng bấm "Gửi lỗi cho nhà phát triển".
- **Ảnh và PDF không bao giờ được gửi đi.** Lọc đường dẫn, tên file, tên user khỏi stack trace trước khi gửi.
- Lúc crash **chỉ ghi file log**. **Lần mở sau** mới hỏi người dùng có gửi không (gửi mạng lúc đang crash không ổn định).
- Một endpoint dùng chung cho báo lỗi và góp ý, đường dẫn có version (`/v1/reports`). App **không ghi cứng** URL của Lambda: đọc `https://getfitpdf.pages.dev/api.json` (`landing/api.json`) để lấy URL, có URL dự phòng trong app. Đổi nền tảng chỉ cần sửa `api.json`.

### Cần chốt trước khi code
- [x] Nền tảng endpoint: **AWS Lambda** (.NET 10, arm64, `ap-southeast-1`), gọi qua **Lambda Function URL**, hạ tầng bằng **AWS SAM**. Code ở `report-endpoint/`.
- [x] Tên miền: chưa mua tên miền riêng. Landing và `api.json` ở **`getfitpdf.pages.dev`** (Cloudflare Pages). Khi cần rate limit tốt hơn thì đặt API Gateway HTTP API phía trước (`report-endpoint/README.md`, mục cuối).
- [x] Nơi nhận báo cáo: **bot Telegram**. Crash gửi thành file `.txt`, góp ý gửi thành tin nhắn. Bot token nằm trong SSM SecureString.

### Task
**E1. Phía app (chưa cần server)**
> ⚠️ Mục 1–2 và phần bắt lỗi tại chỗ đã code, **chưa build, chưa chạy thử**.

- [x] Bắt lỗi toàn cục (`Application.UnhandledException`, `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`), đăng ký trong `App`. Chỉ ghi log, **không** đặt `Handled = true` (sau lỗi lạ, chạy tiếp có thể xuất ra file hỏng).
  - `ErrorLog` (Core, `Services/Diagnostics/`): mỗi lỗi một file trong `LocalFolder\ErrorLogs`. Crash là `crash-*.txt`, lỗi đã bắt được là `error-*.txt`, giữ 5 file mỗi loại. Ghi đồng bộ, không bao giờ ném lỗi.
  - Nội dung: thời gian, nguồn lỗi, phiên bản app, Windows, kiến trúc, HResult, `Exception.ToString()`.
- [x] Lọc dữ liệu cá nhân khỏi log (`ErrorReportSanitizer`): đường dẫn tuyệt đối (ổ đĩa và UNC) thành `<path>.đuôi`, tên user, tên máy. Tên file **không kèm đường dẫn** trong message (ví dụ lỗi của `PdfExporter`) chưa lọc được: người dùng sẽ thấy nguyên văn trước khi gửi.
- [x] Bắt lỗi tại chỗ ở những nơi nghi gây crash (app chạy tiếp): copy địa chỉ trong dialog điện thoại (clipboard bị app khác giữ), mở picker thêm ảnh, mở picker lưu file, kéo thả file, dừng server nhận ảnh.
  - Chỉ **lỗi xuất PDF** ghi `error-*.txt`. Các chỗ còn lại và lỗi mạng khi gửi báo cáo **không ghi log** nữa: do máy user, dev không sửa được, lại đẩy lỗi thật ra khỏi thư mục (giữ 5 file).
- [ ] Unit test cho `ErrorReportSanitizer` (làm cùng C5).
- [x] Lần mở sau có **crash** chưa hỏi: InfoBar "Lần trước FitPDF bị tắt đột ngột" với [Xem và gửi], link "Không hỏi lại" và nút ✕. *Đã build, chưa chạy thử.*
  - Chỉ hỏi về `crash-*.txt`. Mốc là tên file crash mới nhất đã gửi hoặc đã từ chối (`LastHandledCrashLog` trong LocalSettings); có crash mới hơn mốc thì hỏi lại. Nhiều crash gộp thành một báo cáo.
  - "Không hỏi lại" tắt `AskToSendCrashLogs`; bật lại bằng toggle "Báo lỗi" trong Cài đặt.
  - `ErrorReportDialog` hiện nguyên văn log, có ô tuỳ chọn "Lúc đó bạn đang làm gì?".
- [x] Xuất PDF lỗi không rõ nguyên nhân: InfoBar kết quả có nút "Gửi báo lỗi cho nhà phát triển", mở cùng `ErrorReportDialog`. Gửi xong thì ẩn nút. *Đã build, chưa chạy thử.*

**E2. Endpoint**
- [x] Lambda + SAM template: giới hạn kích thước request (body 1 MB, giới hạn từng trường), kiểm tra schema, không đọc IP, không log body, log giữ 14 ngày.
- [ ] Trần chi phí: tài khoản mới chỉ có quota 10 nên đang deploy với `ReservedConcurrency=0` (quota tài khoản là trần); đổi lại 2 khi quota tăng. Tạo AWS Budget bằng tay. **Chưa có rate limit theo IP** (Function URL không hỗ trợ).
- [x] Deploy (`ap-southeast-1`), gửi thử bằng HTTP client: 200 và tin nhắn tới Telegram. SAM tự thêm đủ quyền cho Function URL.
- [x] App đọc `api.json` để lấy URL gửi báo cáo (có URL dự phòng trong app, timeout ngắn). `ReportClient` (Core, `Services/Diagnostics/`), cache 5 phút, chỉ nhận URL https.
- [x] Nút "Gửi" trong dialog (`ReportClient.SendErrorLogAsync`, `kind = "crash"`). Bấm Gửi là cảm ơn ngay (3 giây, bằng góp ý) rồi gửi nền. Crash gửi lỗi (mất mạng): giữ mốc cũ, lần mở sau hỏi lại, **không báo** trong lần chạy này. Lỗi xuất PDF gửi lỗi thì mất báo cáo đó (file log vẫn còn). *Chưa gửi thử thật.*

**E3. Góp ý**
- [x] Form góp ý trong app, dùng chung endpoint. Trường liên hệ không bắt buộc. Nút "Góp ý" cạnh "Cài đặt" mở `FeedbackDialog`, gửi kèm phiên bản ứng dụng và hệ điều hành (không hiển thị giá trị). *Đã build, chưa chạy thử gửi thật.*

**E4. Pháp lý và Store**
- [ ] Privacy policy: thu thập gì, không thu thập gì, giữ bao lâu, cách yêu cầu xoá. Link trong app và trang Store.
- [ ] Khai báo thu thập dữ liệu ở Partner Center.

**Xong khi:** cho app crash có chủ đích, mở lại thấy dialog với nội dung đã lọc (không có tên user, tên file), bấm Gửi thì báo cáo tới nơi nhận. Gửi được góp ý. Privacy policy đã có link trong app.

---

## Phase L — Khổ trang và xem trước bố cục

**Bối cảnh:** trước đây kích thước trang lấy theo số pixel của ảnh (1 px = 0,75 pt). Ảnh điện thoại 4000 px thành trang rất to, ảnh chụp màn hình nhỏ thành trang rất nhỏ, ghép lại trông mất cân đối. Số pixel chỉ nói ảnh nét đến đâu, không nói ảnh nên hiện to bao nhiêu.

### Quyết định đã chốt
- Ba khổ trang: **Vừa khít ảnh** (mặc định; trang rộng bằng A4, cao theo tỉ lệ ảnh, không viền), **Trang A4** (tự xoay dọc/ngang theo ảnh, ảnh vừa khung và căn giữa, lề 1 cm) và **Bản gốc** (như trước đây: 1 px = 0,75 pt).
- Không làm chế độ "Tự động": Vừa khít ảnh đã cho trang đúng A4 với ảnh có dáng giấy A4, và trang dài với ảnh chụp màn hình, nên một chế độ tự động riêng gần như trùng.
- Ở Bản gốc, chiều rộng tối đa của mức nén làm trang nhỏ đi; xem trước có tính đến điều này.
- Khổ trang chỉ đổi bố cục, không đổi ảnh JPEG nhúng bên trong, nên **không ảnh hưởng dung lượng** và không cần ước tính lại.
- Người dùng tự cắt được trong dialog phóng to (xem dưới).
- Xem trước **bố cục** ngay trong app, dựng từ thumbnail sẵn có, không encode. Không xem trước chất lượng nén (đó là việc riêng ở mục mở rộng).
- Trang chép từ PDF đầu vào giữ nguyên khổ. Xem trước tách PDF thành **từng trang đã chọn**, chỉ render khi cuộn tới (lazy) để PDF lớn vẫn nhẹ; trước khi render xong hiện khung A4 dọc.

### Task
- [x] `PageMode` + `ExportOptions.PageMode` (Core).
- [x] `PageLayout` (Core): hàm thuần tính kích thước trang và vị trí ảnh, dùng chung cho `PdfExporter` và xem trước.
- [x] `PdfExporter` dùng `PageLayout`.
- [x] `ExportViewModel`: chọn khổ trang (chip), giữ ngoài `ToOptions()` để không kích hoạt ước tính lại.
- [x] `PreviewViewModel` + `PreviewDialog`: chọn khổ trang, xem danh sách trang theo đúng tỉ lệ.
- [x] Xem trước từng trang PDF đã chọn, render lazy qua `ItemsRepeater.ElementPrepared`, đúng khổ thật của trang.
- [x] Phần "Tuỳ chỉnh khổ trang" thu gọn ở panel xuất, dùng chung trạng thái với dialog xem trước.
- [x] Xem trước tự thu nhỏ khi có trang rộng hơn khung (Bản gốc), vẫn giữ đúng tỉ lệ giữa các trang.
- [x] Dialog rộng hơn (trang A4 hiện rộng 360 px). Ảnh cũng render lại ở 560 px khi cuộn tới (thumbnail 240 px của danh sách bị mờ khi phóng lên), hiện thumbnail cũ trong lúc chờ. Chú thích chỉ ghi "Trang N".
- [x] Sửa lỗi: mở xem trước khi danh sách còn đang tải thì ảnh chưa có kích thước, trang bị vẽ thành A4 và không tự sửa. Giờ dialog hiện "Đang đọc ảnh…" và chỉ dựng trang khi tải xong (dựng lại nếu có file mới từ điện thoại). Trang chưa có ảnh hiện vòng xoay; trang đã cuộn qua khi còn chờ render thì bỏ qua.
- [x] Hàng nút ở thanh đáy: "Xuất PDF" và "Xem trước" (có icon) tỉ lệ 3:2. 2:1 không đủ chỗ cho icon và dễ vỡ khi tăng cỡ chữ Windows.
- [x] Thumbnail trong danh sách to hơn (64×84, hàng cao 96 px). Bấm vào thumbnail mở dialog xem ảnh to (render lại 1600 px, hiện thumbnail cũ trong lúc chờ), chuyển trang trước/sau bằng nút hoặc phím ←/→, đi qua từng trang PDF đã chọn.
- [ ] Kiểm tra trên app: ảnh to và ảnh nhỏ cạnh nhau, ảnh ngang, ảnh chụp màn hình dài, PDF đầu vào (có và không có ô chọn trang, file vài trăm trang cuộn nhanh), giao diện sáng/tối, cỡ chữ Windows 125–150%.

**Xong khi:** xuất một ảnh điện thoại và một ảnh nhỏ, mở PDF thấy hai trang cùng khổ (A4) hoặc cùng chiều rộng (Vừa khít ảnh). Xem trước khớp với file xuất ra.

---

## Phase W — Bản web cho điện thoại (đang cân nhắc, chưa làm)

> Ghi lại hướng đã thảo luận, **chưa chốt và chưa code**. Chỉ bắt đầu sau Phase C.

**Hướng đang nghiêng về:**
- Backend: **ASP.NET Core Web API**, xử lý ảnh trên server, dùng lại `ImageMerger.Core`.
- Frontend: **React + Vite (SPA, TypeScript)**, host tĩnh. Đã cân nhắc Blazor WASM (tải lần đầu nặng trên 4G), Blazor Server (cần giữ kết nối SignalR, không hợp mạng di động), TanStack Start (SSR và server functions trùng vai trò với .NET API).
- Người dùng mục tiêu: người trung niên, dân văn phòng ở Việt Nam, dùng **điện thoại**. Có thể làm PWA thay cho app native.
- Repo: nghiêng về để chung repo với app WinUI cho dễ dùng chung Core.

**Vấn đề đã biết, cần thiết kế khi bắt đầu:**
- **Trình duyệt trong Zalo:** upload và tải file hay lỗi. Cần test sớm, cân nhắc Web Share API để chia sẻ PDF.
- **Dữ liệu cá nhân** (CCCD, hợp đồng…): xoá file ngay sau khi xử lý, file tạm có TTL, không log nội dung ảnh, chỉ HTTPS. Tham khảo Nghị định 13/2023.
- **Băng thông upload:** thu nhỏ ảnh trên trình duyệt trước khi upload.
- **Upload lớn:** giới hạn request body mặc định của Kestrel, multipart streaming.
- **Việc nặng CPU:** hàng đợi job (`Channel<T>` + `BackgroundService`), báo tiến độ bằng polling/SSE, rate limiting, giới hạn số job song song, `ResourceLimits` cho Magick.NET.
- **Ước tính dung lượng:** server đo bytes-per-pixel ở vài mức quality rồi gửi về, client nội suy tại chỗ, kéo slider không cần gọi API.
- **Render thumbnail PDF** trên server không có `Windows.Data.Pdf`, chưa có lời giải.
- **Chi phí server** tăng theo số người dùng (khác với app desktop).

**Cần chốt trước khi làm:**
- [ ] Frontend: React + Vite hay lựa chọn khác.
- [ ] Hosting và ngân sách hằng tháng.
- [ ] Cập nhật `CLAUDE.md` mục 2: "đa nền tảng" đang nằm trong Non-goals.

---

## Dán ảnh bằng Ctrl+V

Người dùng tải từng ảnh từ album Facebook rồi mới thêm vào app. Không tự tải album (Graph API gần như không dùng được, scrape thì vi phạm Điều khoản của Facebook và có thể khiến tài khoản người dùng bị khoá). Thay vào đó: chuột phải vào ảnh, chọn "Sao chép hình ảnh", rồi bấm Ctrl+V trong app.

- [x] `ClipboardImageService`: file đã sao chép (Explorer) thì thêm thẳng; ảnh trong clipboard thì giải mã bằng WIC, lưu PNG vào `ReceivedFileStore` (tên `Ảnh dán N.png` / `Pasted image N.png` theo ngôn ngữ), dọn cùng file nhận từ điện thoại.
- [x] `KeyboardAccelerator` Ctrl+V ở `MainPage`. Ô nhập chữ vẫn dán chữ như thường. Bỏ qua khi đang xuất hoặc khi có dialog mở.
- [x] Clipboard trống hoặc chỉ có chữ: InfoBar hướng dẫn cách sao chép ảnh. Lỗi đọc clipboard: InfoBar cảnh báo.
- [ ] Chạy thử: "Sao chép hình ảnh" trên Facebook (Edge, Chrome), ảnh chụp màn hình (Win+Shift+S), copy file trong Explorer, Ctrl+V khi đang gõ tên file.
- [ ] Thử ảnh PNG trong suốt: kênh alpha bị bỏ, nền có thể thành màu đen.

---

## Phase S — Cài đặt và đa ngôn ngữ

> Chưa build, chưa chạy thử.

### Quyết định đã chốt
- Cài đặt là **trang riêng** (nút bánh răng ở thanh tiêu đề, `Frame` điều hướng, nút Back của `TitleBar`). `MainPage` dùng `NavigationCacheMode="Required"` để quay lại không mất danh sách.
- Ngôn ngữ mặc định **luôn là tiếng Việt**, không theo ngôn ngữ Windows (nhiều người dùng mục tiêu cài Windows tiếng Anh). Không có lựa chọn "Theo Windows".
- Đổi ngôn ngữ cần **khởi động lại app** (`PrimaryLanguageOverride` chỉ có hiệu lực từ lần mở sau). Trang Cài đặt hiện InfoBar có nút "Khởi động lại"; danh sách hiện tại bị mất.
- Chuỗi trong `ImageMerger.Core` là **mã lỗi** (`PageRangeError`, `SourceReadException`), app dịch. Core không chứa chữ hiển thị (trừ trang upload và thông báo 401).
- Trang upload trên điện thoại **theo ngôn ngữ của app**: server thay `<html lang>` khi trả trang, JS chọn bảng chữ `vi`/`en`.
- Số và dung lượng định dạng theo ngôn ngữ app (`CultureInfo.CurrentCulture`): `4,2 MB` / `4.2 MB`.

### Task
- [x] `SettingsService` (`LocalSettings`): theme, ngôn ngữ, giới hạn dung lượng.
- [x] Theme Theo Windows / Sáng / Tối: đổi ngay, kể cả nút của thanh tiêu đề (`AppWindow.TitleBar.PreferredTheme`).
- [x] `AppLanguage` + `Localizer` (`ResourceLoader`, số ít/số nhiều qua hậu tố `_One` / `_Other`).
- [x] `Strings/vi-VN/Resources.resw`, `Strings/en-US/Resources.resw`; manifest khai báo `vi-VN` và `en-US`.
- [x] XAML dùng `x:Uid`. Chữ có in đậm (dialog điện thoại) tách thành nhiều `Run`.
- [x] Chuỗi trong ViewModel và code-behind chuyển sang `Localizer`.
- [x] Trang upload (`index.html`) và thông báo hết hạn song ngữ.
- [x] Build, chạy thử cả hai ngôn ngữ; kiểm tra chữ tiếng Anh có bị tràn/cắt ở các nút chip và thanh đáy.
- [x] Partner Center: thêm trang mô tả Store tiếng Anh (khai báo `en-US` trong manifest thì Store có thể yêu cầu).
- [x] Nhờ người đọc lại bản tiếng Anh.

---

## Nợ kỹ thuật (bàn trước khi làm Settings và Phase E)

- [ ] `ExportViewModel.cs` khoảng 880 dòng, gộp giới hạn, chế độ tự động/tự chỉnh, ước tính, xuất và xuất lại. Settings (nhớ giới hạn, chế độ) sẽ sửa vào đây nhiều, nên cân nhắc tách trước.
- [ ] `MainPage.xaml` khoảng 1240 dòng: tách bớt thành `UserControl` (như `SizeMeter`).
- [x] `App.xaml.cs` vẫn là code template (namespace dạng khối, nhiều `using` thừa): đã dọn khi thêm bắt lỗi toàn cục.

---

## Ý tưởng mở rộng (sau v1.0)

- [ ] Xem trước trước/sau khi nén: phóng to một vùng ảnh để so sánh chất lượng.
- [ ] Xuất ảnh dài (JPEG) để gửi qua ứng dụng chat. Có thể dựa trên code ghép ảnh ở tag `before-pdf-only`.
- [ ] PDF khổ A4 với lề, căn ảnh vừa trang.
- [x] Xoay hoặc crop nhanh từng ảnh (chỉ ảnh, không sửa file gốc). Lưu `ImageEdit` (góc xoay + vùng cắt tỉ lệ 0–1) cho từng ảnh, áp dụng sau `AutoOrient()` ở thumbnail, ước tính (khoá cache có `Edit`) và xuất. Nút ở dialog phóng to (Xoay trái/phải, Cắt ảnh, Khôi phục ảnh gốc) và menu chuột phải (Xoay). Khung cắt tự viết (`CropOverlay`), không dùng `ImageCropper` vì kéo theo Win2D.
  - [x] Nút Xoá (và phím Delete) trong dialog phóng to: ảnh thì xoá cả mục (đi qua Hoàn tác như nút Xoá ở danh sách), trang PDF thì chỉ bỏ trang đó bằng cách viết lại ô "Trang" (`PageRangeParser.Format`); trang cuối của PDF thì xoá cả mục.
  - [ ] Kiểm tra trên app: ảnh dọc/ngang, ảnh HEIC, xoay rồi cắt rồi xoay tiếp, đổi cỡ cửa sổ khi đang cắt, cỡ chữ 125–150%.
- [ ] Xoay/cắt trang PDF đầu vào. Đã thử PdfPig 0.1.16: `SetRotation` chạy trên trang chép (ghi đè, phải cộng với `/Rotate` gốc); CropBox chỉ ghi được bằng reflection vào field private `pageDictionary`, và **chỉ che chứ không xoá** nội dung bị cắt (lộ thông tin nếu người dùng cắt để giấu).
- [x] Đa ngôn ngữ (`.resw`): tiếng Việt và tiếng Anh, xem Phase S.
