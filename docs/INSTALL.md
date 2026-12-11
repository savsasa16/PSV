# รุ่นอนุมัติการเชื่อมต่อจาก Host

ใช้ `artifacts/PSV-Host-Setup-Approval.exe` และ `artifacts/PSV-Client-Setup-Approval.exe` อัปเดตทั้งสองฝั่ง. ข้อมูลจับคู่และ Printer เดิมยังใช้ได้; เฉพาะการขอเชื่อมต่อใหม่เปลี่ยนจากรหัส 6 หลักเป็น Host อนุมัติ.

1. เปิด Host และ Client บน LAN เดียวกัน.
2. Client เปิดแท็บเพิ่ม Host เลือกเครื่อง แล้วกดขอเชื่อมต่อกับ Host.
3. Host เห็นชื่อ Client, IP และรหัสอุปกรณ์ย่อในรายการคำขอ ตรวจว่าเป็นเครื่องที่ต้องการแล้วกดอนุญาตหรือปฏิเสธ. ชื่อเครื่องเป็นข้อมูลที่ Client แจ้งมา.
4. Client ได้รับผลอัตโนมัติ เมื่ออนุมัติแล้วให้เลือก Host ในอุปกรณ์ของฉันและตั้งค่าคิวพิมพ์.

คำขอหมดเวลาใน 2 นาที และ Client ยกเลิกได้. คำขอไม่อนุมัติไม่มีสิทธิ์พิมพ์. Host แจ้งเตือนผ่าน tray และคลิกแจ้งเตือนเพื่อเปิดหน้าจัดการได้ (ขึ้นกับการตั้งค่าการแจ้งเตือนของ Windows). endpoint จับคู่ด้วยรหัสแบบเก่าปิดแล้ว จึงต้องอัปเดต Host ถ้า Client แจ้งว่าไม่รองรับคำขอ.

การตั้งค่าใน Setup.exe ใช้ขั้นตอนเดียวกัน และยังรวมตัวแก้ปัญหา Spooler/Access denied ไว้ด้วย.

ตรวจระบบด้วย `dotnet run --project tests/PsvPrint.ApprovalChecks -c Release` บน Windows โดยต้องให้พอร์ต 38659 ว่าง. ชุดตรวจใช้ Host state แยกในโฟลเดอร์ชั่วคราว ไม่แก้ข้อมูลจริงและไม่พิมพ์เอกสาร.

---
# ติดตั้งด้วย Setup.exe (รุ่นล่าสุด)

- Host: เปิด `artifacts/PSV-Host-Setup.exe`
- Client: เปิด `artifacts/PSV-Client-Setup.exe`

แต่ละไฟล์เป็นตัวติดตั้ง Windows x64 ที่รวมโปรแกรมและ .NET Runtime ไว้แล้ว ไม่ต้องแตก ZIP หรือรัน CMD/PowerShell เอง. ปิดโปรแกรมรุ่นเก่าจาก tray ก่อนติดตั้ง.

ขั้นตอนแรกเลือกโฟลเดอร์ติดตั้งและเปิดพร้อม Windows. ขั้นตอนถัดไปแสดงการตั้งค่าจริงอยู่ภายในหน้าต่าง Setup: Host เลือก Printer และตรวจสถานะออนไลน์; Client จับคู่ Host แล้วกดตั้งค่าคิวพิมพ์และยอมรับ UAC. คิวจะแสดงเป็น `PSV - ชื่อเครื่อง Host` และผูกปลายทางไว้กับ Host นั้น. กดเสร็จสิ้นจึงบันทึก Startup, สร้างทางลัด Start Menu และเริ่มโปรแกรมที่ติดตั้งใน tray.

Setup จะไม่ให้จบถ้า Host ยังไม่พร้อม หรือ Client ยังไม่ได้ตั้งค่าคิวสำเร็จ. ตัวติดตั้งเขียนไฟล์ด้วยสิทธิ์ผู้ใช้ปัจจุบัน; คิวพิมพ์ใช้ตัวช่วยยกระดับสิทธิ์เมื่อกดตั้งค่าคิว. เปิดพร้อม Windows หมายถึงหลังผู้ใช้ล็อกอิน. หากปิด Setup กลางทาง ไฟล์ที่ติดตั้งแล้วจะคงอยู่และสามารถรัน Setup ซ้ำได้.

สร้างตัวติดตั้งซ้ำด้วย `scripts/Build-Setup.ps1` โดยใช้ .NET 10 SDK.

---
# ติดตั้งและเริ่มใช้ PSV Remote Print

แพ็กเกจใน `artifacts` เป็น Windows x64 ที่รวม .NET Runtime แล้ว แตก ZIP ทั้งชุดและดับเบิลคลิก `Setup.cmd` เพื่อคัดลอกโปรแกรมไปยังโฟลเดอร์ติดตั้งถาวรใน LocalAppData และสร้างทางลัดใน Start Menu. จากนั้นทำตาม Setup Wizard ของ Host/Client เลือกเปิดพร้อม Windows แล้วกดเสร็จสิ้นเพื่อทำงานใน tray. คลิกขวาที่ไอคอนเพื่อเปิด Wizard อีกครั้ง เปลี่ยน Startup หรือออกจากโปรแกรม. ก่อนอัปเดตให้เลือกออกจากโปรแกรมเดิมก่อน.

## 1. เตรียมเครื่อง Host

1. ติดตั้ง Printer จริงบน Windows Host ให้พิมพ์ได้จากเครื่อง Host ก่อน.
2. แตก `PSV-Host-win-x64-TrayWizard.zip` แล้วเปิด `PsvPrint.Host.exe`.
3. เลือก Printer จริงจากรายการ. อนุญาตการเชื่อมต่อใน Windows Firewall สำหรับเครือข่าย Private, ถ้ามีหน้าต่างถาม.
4. ปล่อยหน้าต่าง Host เปิดไว้. จะเห็น pairing code ใช้ครั้งเดียวและ TLS fingerprint.

เมื่ออัปเดตจากต้นแบบรุ่นแรก Host จะสร้าง TLS certificate ใหม่ที่มี Server Authentication EKU ให้อัตโนมัติ โดยเก็บ Host ID, agreement key และรายการ Client เดิมไว้. เนื่องจาก fingerprint เปลี่ยน Client ที่จับคู่ไว้ก่อนแล้วต้องถูก revoke จาก Host แล้วจับคู่ใหม่.

## 2. เตรียม Client และจับคู่บน LAN

1. ให้ Host กับ Client อยู่ใน LAN เดียวกัน.
2. แตก `PSV-Client-win-x64-TrayWizard.zip` แล้วเปิด `PsvPrint.Client.exe`.
3. เลือก Host ที่ค้นพบอัตโนมัติ.
4. ตรวจว่า TLS fingerprint บน Client ตรงกับ Host แล้วติ๊กยืนยัน.
5. กรอก pairing code จาก Host แล้วกดจับคู่.

การจับคู่ครั้งแรกต้องอยู่ใน LAN เดียวกัน. หลังจับคู่แล้ว Client จะเลือกส่งตรงใน LAN เมื่อพบ Host.

## 3. เพิ่มคิวพิมพ์ Windows บน Client

1. เปิด `PsvPrint.Client.exe` แล้วกด **ตั้งค่าคิวพิมพ์อัตโนมัติ**.
2. อนุมัติหน้าต่าง UAC. Client จะเปิด Windows XPS Document Writer, ตั้งให้ส่งออก legacy XPS (`.xps`), สร้างคิว `PSV Remote Print` และรีสตาร์ต Print Spooler เพื่อให้ค่านโยบายมีผล. Setup จะไม่รีสตาร์ตถ้ายังมีงานพิมพ์ค้าง; รอให้งานเสร็จแล้วกดปุ่มเดิมอีกครั้ง.
3. ถ้า Windows แจ้งว่าต้องรีสตาร์ต ให้รีสตาร์ตเครื่อง แล้วเปิด Client และกดปุ่มตั้งค่าอีกครั้ง.
4. เปิด Client ค้างไว้ และจากโปรแกรม Windows เช่น Word เลือก Printer `PSV Remote Print` แล้วสั่งพิมพ์.

สคริปต์ setup ทำงานเบื้องหลังโดยใช้สิทธิ์ Administrator. บันทึกการติดตั้งอยู่ใน `C:\ProgramData\PsvRemotePrint`.

คิวนี้เป็น **แนวทดลอง** ที่ใช้ XPS Document Writer v4 และ Local Port ไปยัง named pipe. Host รับ legacy XPS (`.xps`) ผ่าน Windows `PrintQueue.AddJob` และใช้ print ticket ที่ฝังอยู่ในเอกสาร; Host รุ่นนี้แปลง OpenXPS ด้วย Windows XPS OM ก่อนเข้าคิวพิมพ์ด้วย. ถ้าคิวไม่ปรากฏหรือพิมพ์ไม่ผ่าน ให้เก็บข้อความสถานะใน Client ไว้ตรวจต่อ.

ถอนคิวได้จาก PowerShell แบบ Administrator:

```powershell
cd C:\path\to\PSV-Client\scripts
powershell -ExecutionPolicy Bypass -File .\Remove-PSVPrintQueue.ps1
```

## 4. พิมพ์จากนอก LAN

การส่งข้าม Internet ต้องมี PSV Relay ที่ deploy เองและเข้าถึงได้ผ่าน HTTPS. กำหนด Relay URL เดียวกันใน Host และ Client; Host เชื่อมออกไปหา Relay โดยไม่ต้องเปิด inbound port ที่ Host. Relay ไม่ใช่ VPN และไม่ทำ virtual LAN. ดูคำสั่ง Docker ใน README หลัก.

## ข้อควรรู้

- ZIP ปัจจุบันเป็น Windows x64; ARM64 ยังไม่มีแพ็กเกจ.
- Pairing code ใช้ครั้งเดียวและมีอายุ 10 นาที.
- ต้องเปิดแอป Host และ Client ค้างไว้ระหว่างพิมพ์.
- แอปยังไม่ได้เซ็นด้วย certificate สำหรับแจกจ่าย; Windows อาจแสดงคำเตือน publisher.



## UI รุ่นใหม่และยกเลิก Host

Client แยกหน้าอุปกรณ์ของฉัน / เพิ่ม Host / พิมพ์ไฟล์ / นอกเครือข่าย. ในหน้าอุปกรณ์ เลือก Host แล้วกด **ยกเลิกการจับคู่ Host** และยืนยัน. โปรแกรมจะลบข้อมูลจับคู่และ token ของ Host นั้นจาก Client เครื่องนี้ หากเป็นปลายทางของคิว Windows จะล้างการผูกคิวด้วย จึงต้องตั้งค่า Host ใหม่ก่อนพิมพ์ครั้งถัดไป. รายการบน Host จัดการสิทธิ์แยกได้ในหน้า Client ที่อนุญาต.

ตัวติดตั้ง `PSV-Host-Setup.exe` และ `PSV-Client-Setup.exe` เป็นแพ็กเกจ UI ใหม่ล่าสุด. ตรวจการเปิด Setup, การติดตั้งไฟล์, การแสดงหน้าตั้งค่า, dropdown และแท็บจับคู่แล้ว รวมถึงตรวจ logic การลบ Host โดยไม่แก้ข้อมูลจริงของผู้ใช้.

## แก้ Setup ติดงานค้างจาก Printer อื่น

Client Setup รุ่น QueueFix ไม่บังคับรีสตาร์ต Print Spooler และไม่ตรวจงานค้างจาก Printer อื่นก่อนจบการติดตั้ง เพราะ Host ปัจจุบันแปลง OpenXPS ได้แล้ว. หากต้องเปลี่ยนชื่อคิว PSV จะยังตรวจเฉพาะงานค้างในคิว PSV นั้นเพื่อไม่เปลี่ยนชื่อระหว่างมีงาน. โปรแกรมไม่ลบงานพิมพ์ให้เอง.


## ภาษาไทยและ English

รุ่นล่าสุด: `PSV-Host-Setup-TH-EN.exe` และ `PSV-Client-Setup-TH-EN.exe`. ภาษาเริ่มต้นคือไทย หากยังไม่เคยเลือกภาษา. ใช้ปุ่ม **ไทย / EN** ที่มุมบนขวาของ Host, Client และ Setup เพื่อสลับภาษาได้ทันที หรือใช้เมนู Language ใน tray. ภาษาที่เลือกบันทึกไว้สำหรับผู้ใช้ Windows คนปัจจุบัน และใช้เมื่อเปิดโปรแกรมครั้งต่อไป โดยไม่เปลี่ยนข้อมูล Printer หรือการอนุมัติ Client.

คำแปลอยู่ใน `src/Desktop/Strings.json` และ UI ใช้ binding เพื่ออัปเดตเมื่อเปลี่ยนภาษา. ตรวจคำแปลและการสลับภาษาได้ด้วย `dotnet run --project tests/PsvPrint.LanguageChecks -c Release`. ชุดตรวจนี้ไม่แก้การตั้งค่าภาษาที่ผู้ใช้บันทึกไว้.
