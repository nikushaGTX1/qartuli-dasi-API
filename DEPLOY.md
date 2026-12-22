# ქართული დასი — API: Railway-ზე გაშვება

## 1. Railway პროექტი
1. Railway → New Project → **Deploy from GitHub repo** → ეს რეპოზიტორია (`Dockerfile` ავტომატურად აღმოჩნდება).
2. იმავე პროექტში: **+ New → Database → PostgreSQL**.
3. API სერვისი → **Settings → Networking → Generate Domain** (ან დაამატეთ `api.kartulidasi.ge`).

## 2. Variables (API სერვისზე)
| ცვლადი | მნიშვნელობა |
|---|---|
| `DATABASE_URL` | `${{Postgres.DATABASE_URL}}` |
| `Jwt__Secret` | შემთხვევითი 48+ სიმბოლო (`openssl rand -base64 48`) |
| `Admin__Email` | პირველი მთავარი ადმინის ელფოსტა |
| `Admin__Password` | დროებითი პაროლი (10+ სიმბოლო, ასოები+ციფრები) |
| `Admin__Name` | სახელი |
| `Cors__Origins` | `https://kartulidasi.ge,https://www.kartulidasi.ge` (+ Render-ის მისამართი) |
| `R2__AccountId` | Cloudflare → R2 → Account ID |
| `R2__AccessKeyId` / `R2__SecretAccessKey` | R2 → Manage API tokens → Object Read & Write (მხოლოდ ამ bucket-ზე) |
| `R2__Bucket` | მაგ. `kartuli-dasi-media` |
| `R2__PublicBaseUrl` | bucket-ის საჯარო მისამართი, მაგ. `https://media.kartulidasi.ge` |

* პირველი ადმინი იქმნება მხოლოდ მაშინ, როცა ბაზაში არცერთი ადმინი არ არის. შესვლის შემდეგ შეცვალეთ პაროლი („ჩემი ანგარიში“) და `Admin__Password` წაშალეთ Railway-დან.
* ცხრილები იქმნება ავტომატურად გაშვებისას (EF migrations).
* R2-ის გარეშე სურათები ინახება კონტეინერში და **ყოველ deploy-ზე იკარგება** — საიტისთვის R2 აუცილებელია.

## 3. საიტი (Angular, Render)
`src/environments/environment.ts` → `apiUrl` ჩაწერეთ API-ს მისამართი (მაგ. `https://api.kartulidasi.ge`), push → Render თავად განაახლებს.
ადმინ პანელი: `https://<საიტი>/admin`

## 4. შემოწმება
`https://<api>/health` → `{"status":"ok"}`
