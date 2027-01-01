# Running the HelpDesk on Azure

One small server runs the web app and the API in Docker, with HTTPS in front. The database is Azure SQL. Uploaded files stay on the
server and are copied to a private storage account every night.

```mermaid
flowchart LR
    Visitor -->|HTTPS| Proxy
    subgraph Server["Server (Ubuntu, Docker)"]
        Proxy["proxy: Caddy, certificate"] --> Web["web: nginx and Angular"]
        Web --> Api["api: ASP.NET Core"]
        Api --> Files[("uploads")]
    end
    Api --> Sql[("Azure SQL")]
    Api -->|SMTP| Mail["Email provider"]
    Files -->|every night| Backup[("Storage account")]
```

Only ports 80 and 443 are open to everyone. SSH is open to one address, and the database only to the server.

| File | What it is |
| --- | --- |
| `azure/main.bicep`, `azure/cloud-init.yml` | Create everything in Azure and prepare the server |
| `compose.yml`, `Caddyfile` | What runs on the server |
| `.env.example`, `new-env.sh` | The settings, and a script that makes `.env` with fresh secrets |
| `deploy.sh` | Installs, updates or goes back to a version |
| `backup-uploads.sh`, `restore-uploads.sh` | Save and put back the uploaded files |

## First installation

You need an Azure subscription, an account with an email provider that offers SMTP (for example Brevo), and seven different email
addresses for the first users.

### 1. Make the images available

Every push to `main` that passes all checks publishes `helpdesk-api` and `helpdesk-web` to the GitHub container registry. New packages
are private: open each one under **Packages** on your GitHub profile, then **Package settings**, **Change visibility**, **Public**. They hold
the same code as this repository and no secrets.

### 2. Make an SSH key (on your own computer, in PowerShell)

```powershell
ssh-keygen -t ed25519 -f "$HOME\.ssh\helpdesk"     # choose a passphrase
Get-Content "$HOME\.ssh\helpdesk.pub"              # the public key, needed in step 3
Invoke-RestMethod https://api.ipify.org            # your own address, needed in step 3
```

Keep the file without `.pub` to yourself.

### 3. Create everything in Azure (in Azure Cloud Shell, Bash)

```bash
git clone --depth 1 https://github.com/unironic-sujal/IT-Support--HelpDesk-System.git
cd IT-Support--HelpDesk-System/deploy/azure
az group create --name helpdesk --location centralindia
az deployment group create --resource-group helpdesk --template-file main.bicep \
  --parameters dnsLabel=CHOOSE-A-NAME adminAddress=YOUR.ADDRESS/32 sshPublicKey="ssh-ed25519 AAAA..." \
  --query "properties.outputs.{domain:freeDomain.value, address:serverAddress.value, sql:sqlServer.value, backup:backupAccount.value, signIn:signIn.value}"
```

It asks for `sqlAdminPassword`. Choose 12 or more characters with upper case, lower case, a digit and `_` or `!`, and keep it in a password
manager. Write down the five lines it prints. Running the command again changes nothing that is already right.

### 4. Choose the address

The free `domain` from step 3 works at once. For a domain of your own, add an **A** record that points to `address`, and wait until
`nslookup your.domain` answers with it. The certificate cannot be issued before that.

### 5. Prepare the email provider

Verify your sending domain or address with the provider and create an SMTP key. With your own domain, add the SPF, DKIM and DMARC records
the provider shows, or the emails end up in spam.

### 6. Install the site (on the server)

```powershell
ssh -i "$HOME\.ssh\helpdesk" azureuser@ADDRESS
```

```bash
cloud-init status --wait                 # the first start takes a few minutes
git clone --depth 1 https://github.com/unironic-sujal/IT-Support--HelpDesk-System.git /opt/helpdesk
cd /opt/helpdesk/deploy
bash new-env.sh
nano .env                                # replace every CHANGE_ME
bash deploy.sh
```

### 7. Sign in

1. Read the first password with `grep FIRST_ADMIN_PASSWORD .env` and sign in with the address you chose for Asha. You have to choose a
   new password, and the first one stops working.
2. Ask the other six to open the site and use **Forgot your password?**. Each gets a link by email and chooses a password. Nobody has a
   password before that, so none has to be passed on.
3. Run `bash backup-uploads.sh` once. It must say `Saved`.

The first users are created only in an empty database. Add, change and deactivate people on the Users page from then on.

## Updates

```bash
cd /opt/helpdesk && git pull && cd deploy && bash deploy.sh
```

Visitors notice a few seconds of interruption. If the tables cannot be updated, the running version stays as it is.

To go back, give the first seven characters of an older commit on `main`: `bash deploy.sh 301f7a2`. Only versions published since this
set-up exist. Going back does not undo changes to the tables.

## Backups

- **Database:** Azure SQL keeps 7 days. In the portal, open the database, choose **Restore** and a time. It becomes a new database; put its name
  in `SQL_DATABASE` in `.env` and run `bash deploy.sh`.
- **Uploaded files:** copied every night at 20:30 UTC and kept for 30 days. Check with `journalctl -t helpdesk-backup`.
  To put a copy back: `bash restore-uploads.sh uploads-YYYYMMDD-HHMMSS.tar.gz`.
- Both live in the same subscription, so they are lost with it. Before a subscription ends, follow the next section.

## Moving to another Azure account

1. In the portal, open the SQL server, **Networking**, and add your own address. Export the database in SQL Server Management Studio with
   **Tasks**, **Export Data-tier Application** (a `.bacpac` file). Stop the site first (`docker compose stop api`), so nothing is added after the export.
2. Run `bash backup-uploads.sh` and download the newest file from the storage account.
3. Do steps 2 to 4 of the installation in the new account. Delete its empty `HelpDesk` database and import the `.bacpac` under the same name, in the Basic size.
4. Copy `.env` to the new server and change `SQL_SERVER`, `SQL_ADMIN_PASSWORD`, `BACKUP_ACCOUNT` and, if it is different, `DOMAIN`.
5. Run `bash deploy.sh`, then `bash restore-uploads.sh` with the downloaded file.
6. Point your domain to the new address. People keep their accounts and passwords.

## When something is wrong

| What you see | What to do |
| --- | --- |
| The site does not open | `docker compose ps` and `docker compose logs proxy --tail 50`. The certificate needs ports 80 and 443 and a domain that points to the server. |
| `/status` says the API is not healthy | `docker compose logs api --tail 50`. Check that the database is running in the portal. |
| `deploy.sh`: the database server refused the connection | Check `SQL_SERVER` and `SQL_ADMIN_PASSWORD` in `.env`. |
| No emails | `docker compose logs api` and look for `could not be sent`. Check the SMTP settings and the sender address. |
| SSH does not answer | Your own address has changed. Update the rule `ssh-from-admin` of `helpdesk-nsg` in the portal. |

Secrets are only in `.env` on the server. To change one, edit `.env` and run `bash deploy.sh`. A new `JWT_SIGNING_KEY` signs everyone out.

## Limits to know about

- There is one server. When it restarts for updates (at 21:30 UTC, when one needs it), the site is away for a minute or two.
- Emails wait in memory while they are sent, so a restart at that moment can lose one. The notification in the app is not affected.
- Uploaded files are not scanned for malware. The server is too small for a scanner.
