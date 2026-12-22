# Belege

Belege keeps your receipts in one place: you take a photo or choose a file, Belege reads it, you check that the lines add up to the total and confirm, and you find it again by day.

## What it does

- **A photo or a file is enough.** Belege reads the shop, day, lines and total; a PDF or several photos of a long receipt work too. You see the original beside the lines and can open it full screen. What it cannot read, or is not sure about, waits for you and says why.
- **It learns.** What you confirm and correct helps it read the next receipt of the same shop.
- **Every receipt by day.** The list groups your receipts by day with the sum of each day, and you step through the months.
- **Check before you trust.** The sums box shows the total on the receipt, the total of the lines and the difference, and says why a receipt still waits.
- **You decide.** Accept a difference on purpose, then confirm. Change an amount later and the receipt goes back to "to check".
- **Nothing gone by accident.** A deleted receipt stays in the bin for 30 days; one tap takes the delete back.
- **Yours alone.** Nobody else sees your receipts. Sharing with a person comes later.
- **Use it like an app.** Install it on the home screen of your phone; it follows your light or dark setting and speaks German and English.

You can also enter a receipt by hand.

## Install

You need Docker with Compose. In the folder of this repository:

```bash
docker compose up -d --build
```

```bash
docker compose logs app
```

Open `http://localhost:8080`. At the first start the setup asks for the setup code from the log, then creates the first account
(password, authenticator app, recovery codes). There is nothing to configure in files: the settings live in the app.

For anything but this machine, put a reverse proxy with HTTPS in front and set its address in the app (Settings, Installation, trusted proxies).

**If nobody can sign in** (for example the hub took the administrator's role): create an empty file `emergency` in the data folder and restart the app, `docker compose exec app touch /data/emergency && docker compose restart app`. Read the emergency code in the log (`docker compose logs app`), open `/emergency` within 30 minutes and make a new administrator. The file is deleted at the start and the code works once.

**Update:** get the new version of the repository and run `docker compose up -d --build` again; the database is brought up to date at the start.

**Backup:** everything worth keeping is in two volumes, `db` (the database) and `data` (the server's key file). Back up both.

## More

- Working on Belege: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md)
- What changed in each version: [CHANGELOG.md](CHANGELOG.md)
- The rules of the app family: [base/RULES.md](base/RULES.md)
