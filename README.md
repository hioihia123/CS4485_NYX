# NYX Insights

**Machine Learning-Based Stress and Sleep Efficiency Prediction**  
Senior Design Capstone · The University of Texas at Dallas · Fall 2026

Team: Victor Nguyen Phung, Ryan Larrison, Sreenidhi Gowri Sridhar, Jaya Vardhini Akurathi, Jesus Mercado, and Hosanna Pyles.  
Faculty supervisor: Hao Zhou.

NYX Insights is a cloud-based wellness application that converts wearable or manually entered health measurements into estimated current-day stress (1–5), predicted next-night sleep efficiency (0–100%), personal and population anomaly comparisons, and natural-language AI explanations. It is an experimental wellness tool, not a clinical diagnostic system.

- Repository: <https://github.com/hioihia123/CS4485_NYX>
- Web application branch: `feature/final-nyx-integration`
- Model source and trained bundle branch: `anomaly-detection-final`
- Hosted application: <https://nyx-insights.fun> (availability depends on the team maintaining its cloud services)

## 1. Source versions and architecture

This guide documents the following inspected source revisions. Pin these commits to reproduce the reviewed implementation rather than relying on changing branch heads.

| Component | Branch | Commit |
|---|---|---|
| Web application | `feature/final-nyx-integration` | `cef7525d6288c9567a32e591ac1bc03d70b4fb99` |
| V16 model and anomaly detection | `anomaly-detection-final` | `5b11ff8ed67dca2fff2ee02e9c6a07b39e1511cb` |

The web branch includes the merged refined LLM prompt and final interface changes. **The model source, trained artifacts and cleaned training data are on a separate branch**, not in the web checkout. Both branches are needed for a reproducible source submission.

```mermaid
flowchart TD
    U[User / browser] <-->|HTTPS| W[ASP.NET Core 8 web application on Azure App Service]
    W <-->|OAuth 2.0 / health API| G[Google Health / Fitbit]
    W <-->|Authenticated JSON REST API| M[Python FastAPI prediction service on Azure App Service]
    W <-->|EF Core / Npgsql| D[(Azure PostgreSQL)]
    W <-->|Azure identity / project agent| F[Microsoft Foundry / OpenAI LLM]
    M --> S[Gradient Boosting stress regression]
    M --> N[Random Forest sleep baseline + delta]
    S --> A[Statistical z-score anomaly comparisons]
    N --> A
```

Manual entry originates in the browser. Google Health retrieval is performed by the backend. The prediction service returns numerical predictions and anomaly results to the backend, which obtains an LLM explanation and persists the result. The browser displays these results and historical trends. GitHub Actions builds and deploys the web application. No Azure Functions, Blob Storage pipeline, PyTorch autoencoder or Azure ML managed scoring endpoint is required by the reviewed implementation.

## 2. Project structure

### Web application branch

```text
CS4485_NYX/
├── .github/workflows/                    # Azure deployment workflows
├── global.json                           # .NET SDK selection
├── NyxInsightsWeb.sln
└── NyxInsightsWeb/
    ├── NyxInsightsWeb.csproj              # Target framework and NuGet packages
    ├── Program.cs                        # DI, routing, Identity and EF Core setup
    ├── appsettings.json                  # Non-secret configuration defaults
    ├── appsettings.Development.json
    ├── Properties/launchSettings.json    # Local HTTPS/HTTP launch profiles
    ├── Areas/Identity/Pages/Account/     # Login, registration and logout
    ├── Controllers/
    │   ├── HomeController.cs
    │   ├── AuthController.cs
    │   ├── PredictionsController.cs      # Manual prediction, explanation, history
    │   ├── GoogleHealthController.cs     # OAuth, token refresh, prediction
    │   ├── GoogleHealthController.HealthSummary.cs
    │   ├── GoogleHealthController.CheckIn.cs
    │   └── FoundryController.cs
    ├── Services/
    │   ├── GoogleHealthAuthService.cs    # OAuth authorization and code exchange
    │   ├── GoogleHealthDataService.cs    # Wearable retrieval and request construction
    │   ├── AzureMlPredictionService.cs   # HTTP client for current FastAPI service
    │   ├── FoundryAgentService.cs        # AI explanation through Foundry
    │   └── PredictionStorage.cs         # Validate and map V16 results
    ├── Models/                          # Health input and persistence entities
    ├── Data/ApplicationDbContext.cs      # PostgreSQL mapping and Identity context
    ├── Migrations/                      # EF Core database schema migrations
    ├── Views/                           # Razor pages and dashboard
    └── wwwroot/
        ├── css/                         # Layout and dashboard styles
        ├── js/                          # Wearable and anomaly rendering
        ├── images/
        └── lib/                         # Vendored browser dependencies
```

`AzureMlPredictionService.cs` retains its historical filename, but sends requests to the configured FastAPI scoring URI, not necessarily Azure ML.

### Model branch

```text
Nyx_New_Model_V16_Latest/
├── README.md                         # Model-specific documentation
├── ARCHITECTURE.md
├── INPUT_CONTRACT.md
├── requirements.txt
├── Dockerfile                        # Training image, not API server
├── daily_clean.csv
├── hourly_clean.csv
├── train_nyx_model_v16.py             # Model training / cross-validation
├── nyx_v16_features.py                # Feature engineering
├── score.py                          # Load models and score JSON requests
├── sample_request.json                # Reproducible sample input
├── test_local_v16.py                  # Scoring and anomaly assertions
├── setup_python314.bat
├── run_training.bat
├── run_local_test.bat
├── run_training_docker.bat
└── model_bundle_v16/
    ├── stress_model.pkl
    ├── sleep_model.pkl
    └── metadata.json                 # Feature lists, population statistics, metrics
```

The model branch does not include the deployed FastAPI wrapper. Section 5 supplies a compatible local reproduction wrapper. It is not claimed to be the original deployed wrapper; include that original deployment source and its dependency lock in the submission if available.

## 3. Hardware and software requirements

| Requirement | Version / purpose |
|---|---|
| Computer | Windows, macOS or Linux with supported .NET and Python runtimes |
| Web browser | Current Chrome, Edge, Firefox or Safari; JavaScript and cookies enabled |
| Git | Clone the two source branches |
| .NET SDK | 8.0.426 (root `global.json`, latest patch roll-forward) |
| ASP.NET Core | .NET 8 |
| PostgreSQL | Reachable PostgreSQL instance; PostgreSQL 16 is a suggested development option, not the verified production server version |
| EF Core CLI | 8.0.31 recommended, matching EF Core Design package |
| Python | 3.14, as specified by the model setup and Dockerfile |
| scikit-learn | 1.8.0, as pinned by the model Dockerfile |
| pandas | 3.0.6, as pinned by model requirements |
| Other model packages | NumPy, SciPy, joblib, threadpoolctl; not pinned in the inspected requirements |
| FastAPI and Uvicorn | Required for the local compatibility wrapper; choose and record working versions |
| Azure CLI | Required for local Azure CLI-based Foundry authentication; optional for model-only testing |
| Google Cloud project | Google Health API enabled, OAuth web client configured; required only for wearable mode |
| Microsoft Foundry project | Deployed OpenAI model and configured agent, with authorized Azure identity; required for AI explanations |
| Fitbit device | Optional for manual entry and model-only tests; compatible device/account with synchronized data for live wearable mode |
| Internet | Required for Google Health, hosted predictor, cloud database, and Foundry |

Key NuGet dependencies (automatically restored by `dotnet restore`):

| Package | Version |
|---|---|
| Microsoft.EntityFrameworkCore / Design | 8.0.31 |
| Npgsql.EntityFrameworkCore.PostgreSQL | 8.0.11 |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 8.0.11 |
| Microsoft.AspNetCore.Identity.UI | 8.0.31 |
| Azure.AI.Projects | 2.0.1 |
| Azure.AI.Extensions.OpenAI | 2.0.0 |
| Azure.Identity | 1.21.0 |
| Google.Apis.Auth | 1.78.0 |
| Newtonsoft.Json | 13.0.4 |

The full dependency list is in `NyxInsightsWeb.csproj`. No Node.js build is necessary for the Razor application. No GPU is required by the final regression architecture; available RAM and CPU affect retraining time. Exact production PostgreSQL, Foundry model deployment, and complete Python dependency versions must be recorded separately by the team.

## 4. Installation and setup

### 4.1 Clone both branches

Run in a new workspace using Bash/zsh (macOS/Linux or Git Bash on Windows). In PowerShell, use equivalent commands and adjust activation/environment-variable syntax where noted.

```bash
mkdir nyx-reproduction
cd nyx-reproduction

git clone --branch feature/final-nyx-integration --single-branch \
  https://github.com/hioihia123/CS4485_NYX.git web

git clone --branch anomaly-detection-final --single-branch \
  https://github.com/hioihia123/CS4485_NYX.git model

# Optional: reproduce the reviewed revisions exactly.
git -C web checkout --detach cef7525d6288c9567a32e591ac1bc03d70b4fb99
git -C model checkout --detach 5b11ff8ed67dca2fff2ee02e9c6a07b39e1511cb
```

If the repository is private, obtain collaborator access first. Use authorized Git credentials. Do not switch the model checkout to the web branch or merge unrelated deployment histories.

### 4.2 Set up the development database

Use a fresh, isolated database, never the live production database. One reproducible option is a local PostgreSQL 16 Docker container (Docker is optional; an existing development PostgreSQL server is also suitable).

```bash
# Replace the example password with your own development-only password.
docker run --name nyx-postgres \
  -e POSTGRES_DB=nyx_dev \
  -e POSTGRES_USER=nyx_dev \
  -e POSTGRES_PASSWORD=CHANGE_ME_DEV_ONLY \
  -p 127.0.0.1:5432:5432 \
  -v nyx_pgdata:/var/lib/postgresql/data \
  -d postgres:16

docker exec nyx-postgres pg_isready -U nyx_dev -d nyx_dev
```

If using Azure PostgreSQL instead, create an isolated development database and restricted login, use its server hostname and TLS settings, and authorize only the developer's required network access. Obtain credentials securely from the administrator; do not share the production administrator connection string.

### 4.3 Configure the web application

From the `nyx-reproduction` directory:

```bash
cd web/NyxInsightsWeb

dotnet --version
dotnet restore
dotnet dev-certs https --trust

dotnet user-secrets set 'ConnectionStrings:DefaultConnection' \
  'Host=localhost;Port=5432;Database=nyx_dev;Username=nyx_dev;Password=CHANGE_ME_DEV_ONLY'
```

Use your actual development database password. On Linux, if automatic HTTPS certificate trust is unsupported, follow the .NET SDK/browser trust procedure; do not disable TLS validation for production.

Install the EF migration tool if it is not installed:

```bash
dotnet tool install --global dotnet-ef --version 8.0.31
# If already installed, check its version with dotnet ef --version.
dotnet ef database update -- --environment Development
dotnet ef migrations list -- --environment Development
dotnet build
```

Ensure the database is ready and `dotnet-ef` is on PATH. Migrations create Identity tables, `HealthPredictions`, `ConnectedHealthAccounts`, and `StressSurveyEntries`, including the enhanced V16 prediction schema. Do not generate new migrations simply to run the project.

### 4.4 Configuration reference

Set the values with `dotnet user-secrets set "KEY" "VALUE"` from `web/NyxInsightsWeb`. The project already declares a UserSecretsId. The following are placeholders, not real credentials.

| Local configuration key | Azure App Service environment setting | Required for / value |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | Database connection string |
| `NyxPredictor:ScoringUri` | `NyxPredictor__ScoringUri` | `http://127.0.0.1:8000/score` for local wrapper; or authorized hosted V16 endpoint |
| `NyxPredictor:ApiKey` | `NyxPredictor__ApiKey` | Same key as predictor environment variable `NYX_API_KEY` |
| `GoogleHealth:ClientId` | `GoogleHealth__ClientId` | Google OAuth client ID |
| `GoogleHealth:ClientSecret` | `GoogleHealth__ClientSecret` | Google OAuth client secret |
| `GoogleHealth:RedirectUri` | `GoogleHealth__RedirectUri` | Local: `https://localhost:7135/googlehealth/callback`; hosted: `https://nyx-insights.fun/googlehealth/callback` |
| `Foundry:ChatCompletionsUrl` | `Foundry__ChatCompletionsUrl` | Foundry **project endpoint**, not a generic chat-completions URL |
| `Foundry:AgentName` | `Foundry__AgentName` | Existing configured Foundry agent name |

Do not commit secrets or paste them into issue reports, screenshots or the README. Local user secrets are not copied through Git. Azure configuration uses double underscores for nested keys. The predictor key is sent server-to-server as `X-Nyx-Api-Key`.

### 4.5 Configure Google Health (optional for manual entry)

1. In an authorized Google Cloud project, enable the Google Health API and configure the OAuth consent screen.
2. Create or use a web application OAuth client. If the application is in testing mode, authorize the test user's Google account and verify access to the required health scopes.
3. Register the exact local redirect URI `https://localhost:7135/googlehealth/callback`. For authorized production deployment also register `https://nyx-insights.fun/googlehealth/callback`.
4. Store the client configuration locally:

```bash
dotnet user-secrets set 'GoogleHealth:ClientId' 'YOUR_GOOGLE_CLIENT_ID'
dotnet user-secrets set 'GoogleHealth:ClientSecret' 'YOUR_GOOGLE_CLIENT_SECRET'
dotnet user-secrets set 'GoogleHealth:RedirectUri' 'https://localhost:7135/googlehealth/callback'
```

The integration requests read-only Google Health activity/fitness, health metrics/measurements, sleep and mindfulness permissions. Synchronize a compatible Fitbit account/device using the supported Google Health workflow before connecting it to NYX. A new or empty account may have no useful historical measurements. Access is subject to Google API availability, consent, scopes, quotas and test-user restrictions.

### 4.6 Configure Microsoft Foundry (optional for numerical tests)

Use an existing authorized Microsoft Foundry project containing an OpenAI deployment and a configured agent. Obtain the project endpoint and agent name from the project owner. The service uses `AIProjectClient` and `DefaultAzureCredential`, not a browser-supplied LLM key.

```bash
az login
# Select the authorized subscription if necessary:
az account set --subscription 'YOUR_SUBSCRIPTION_ID'
dotnet user-secrets set 'Foundry:ChatCompletionsUrl' 'YOUR_FOUNDRY_PROJECT_ENDPOINT'
dotnet user-secrets set 'Foundry:AgentName' 'YOUR_AGENT_NAME'
```

The executing identity must have the Foundry data-plane permissions needed to call the agent, including the applicable agent write permission. Ask the project owner for an appropriately scoped role; do not grant broad subscription permissions just to resolve a 403. The production app should use its authorized managed identity. If Foundry fails, the main prediction flow catches explanation failures and can still return numerical predictions; the explanation may display an error rather than a useful analysis.

## 5. Run the V16 prediction service

### 5.1 Install the model environment and test offline

Open a second terminal, navigate to `nyx-reproduction/model/Nyx_New_Model_V16_Latest`, and run:

```bash
python3.14 -m venv .venv
source .venv/bin/activate
python -m pip install --upgrade pip
python -m pip install -r requirements.txt scikit-learn==1.8.0
python test_local_v16.py
```

On Windows, the checked-in `setup_python314.bat` and `run_local_test.bat` provide the original setup/test workflow. Alternatively use `py -3.14 -m venv .venv` and `.venv\Scripts\Activate.ps1` in PowerShell before running the Python commands. Only load trusted model pickle files. If deserialization fails due to version incompatibility, reproduce the original training dependency versions or train new artifacts using Section 8; do not load arbitrary pickles.

Expected final line: `All V16 anomaly-detection checks passed.` The test uses checked-in sample data and verifies the response structure, personal baselines, insufficient history, stale history, flat history, and high/low anomalies. This requires no database, Fitbit, Google or Azure credentials.

### 5.2 Start a local compatible FastAPI wrapper

The original Azure App Service wrapper is not present in the two inspected source revisions. The following wrapper is supplied specifically for local reproduction of the existing `score.init()` / `score.run()` interface. Save it as `local_api.py` in the model directory (or copy the companion `local_api.py` included with this documentation).

```python
import hmac
import json
import os
from contextlib import asynccontextmanager

from fastapi import FastAPI, Header, HTTPException
import score

@asynccontextmanager
async def lifespan(app):
    score.init()
    yield

app = FastAPI(lifespan=lifespan)

@app.get('/health')
def health():
    return {'status': 'ok', 'model_version': '16.0',
            'anomaly_detection_enabled': True}

@app.post('/score')
def predict(payload: dict, x_nyx_api_key: str | None = Header(default=None)):
    key = os.environ.get('NYX_API_KEY')
    if not key:
        raise HTTPException(503, 'Prediction key is not configured')
    if not x_nyx_api_key or not hmac.compare_digest(x_nyx_api_key, key):
        raise HTTPException(401, 'Invalid prediction key')
    result = json.loads(score.run(payload))
    if 'error' in result:
        raise HTTPException(500, 'Prediction failed')
    return result
```

In the activated Python environment:

```bash
python -m pip install fastapi uvicorn
# Use a development-only key. Do not reuse production credentials.
export NYX_API_KEY='CHANGE_ME_LOCAL_PREDICTOR_KEY'
python -m uvicorn local_api:app --host 127.0.0.1 --port 8000
```

PowerShell: `$env:NYX_API_KEY = 'CHANGE_ME_LOCAL_PREDICTOR_KEY'`.

From another terminal in the model directory, test the local service with the same development key:

```bash
curl -fsS http://127.0.0.1:8000/health
curl -fsS -X POST http://127.0.0.1:8000/score \
  -H 'Content-Type: application/json' \
  -H 'X-Nyx-Api-Key: CHANGE_ME_LOCAL_PREDICTOR_KEY' \
  --data-binary @sample_request.json
```

If successful, the HTTP response is 200 and contains `model_version`, `predictions`, `anomaly_detection`, `sleep_prediction_details`, `selected_inputs`, and `input_summary`. A wrong key returns 401. This wrapper is bound to loopback and is a development aid, not a hardened public deployment.

### 5.3 Point the web application at the predictor

In the web application directory:

```bash
dotnet user-secrets set 'NyxPredictor:ScoringUri' 'http://127.0.0.1:8000/score'
dotnet user-secrets set 'NyxPredictor:ApiKey' 'CHANGE_ME_LOCAL_PREDICTOR_KEY'
```

Alternatively, when the team permits hosted-service use, use `https://nyx-predictor-v16-anomaly-4485.azurewebsites.net/score` and obtain its current API key securely. Do not rely on the previous V1 or non-anomaly endpoint. The hosted service's live availability is not guaranteed.

## 6. Run the web application

In `web/NyxInsightsWeb`:

```bash
dotnet restore
dotnet build
dotnet run --launch-profile https
```

Expected local addresses: `https://localhost:7135` and `http://localhost:5157`. Open <https://localhost:7135> and register a development account, then sign in. Keep the local predictor and database running. Google Health and Foundry are required only for the respective integration features.

### 6.1 Manual Entry (no wearable required)

Select Manual Entry and enter the following illustrative measurements for a valid non-future date. These are synthetic example inputs taken from the model sample's daily record; a manual request omits its hourly and wearable history, so it need not match the model-only sample prediction.

| Field | Example |
|---|---:|
| Average heart rate (BPM) | 81.4 |
| Mindfulness session (0 = no, 1 = yes) | 0 |
| Exertion points percentage (sample representation) | 0.68 |
| Very active minutes | 22 |
| Moderately active minutes | 18 |
| Lightly active minutes | 145 |
| Sedentary minutes | 930 |
| Heart rate zone 1 minutes | 132 |
| Heart rate zone 2 minutes | 14 |
| Heart rate zone 3 minutes | 2 |
| Steps | 8450 |
| Calories | 2240 |
| Observed sleep efficiency (optional) | 93% |

The manual form requires the original 12 measurements; observed sleep efficiency is optional. Use the UI's units and validation. The typed predictor contract represents mindfulness as a Boolean. The model's sample uses exertion as a fraction; do not substitute a Fitbit stress-management score for this input.

Click the prediction/analyze button. Expect stress (1–5), next-night sleep efficiency (0–100%), anomaly comparisons and the explanation if Foundry is configured. The manual flow can reuse prior self-reported stress records for the same user, but does not retrieve Fitbit hourly history. Personal comparisons without sufficient history should be unavailable rather than fabricated.

### 6.2 Google Health / Fitbit mode

1. Sign in to your NYX development account, navigate to Google Health, and connect the Google account that contains Fitbit data.
2. Complete the consent flow. Verify that the browser returns to the local NYX callback and dashboard.
3. Synchronize available health measurements. Select a valid date and review daily/hourly measurements and trends.
4. Enter the requested self-reported stress score (1–5) for the prediction date and generate a prediction. The current reviewed Google Health prediction endpoint still requires this value. It saves that actual survey for future use but excludes it from same-day prediction inputs.
5. Review stress, next-night sleep efficiency, anomaly results, and the Foundry explanation. Refresh the page and check prediction history.

Use a separate NYX account/database for development. Sharing the production account and database may cause encrypted Google tokens to become unreadable across environments because ASP.NET Data Protection keys differ.

### 6.3 API reference

The web endpoints below require the appropriate authenticated NYX session. Use the browser UI to test them; do not copy session cookies into documentation or shared commands.

| Method and path | Purpose |
|---|---|
| `GET /googlehealth/connect` | Begin Google OAuth authorization |
| `GET /googlehealth/callback` | OAuth callback (requires valid state and code) |
| `GET /googlehealth/status` | Report connection state |
| `GET /googlehealth/health-summary?endDate=YYYY-MM-DD&days=30&tz=America%2FChicago` | Daily/hourly wearable summary (7, 14 or 30 days) |
| `POST /googlehealth/predict` | Save current survey, retrieve health history, score, explain and persist |
| `POST /googlehealth/stress-checkin-predict` | Additional check-in/scoring endpoint; does not implement the full explanation/persistence flow of `/predict` |
| `POST /api/predictions/predict` | Manual numerical prediction |
| `POST /api/predictions/predict-and-explain` | Manual prediction, explanation and persistence |
| `GET /api/predictions/history` | Current user's saved predictions |

Example Google Health prediction body (change date to a valid date with data):

```json
{
  "date": "2026-12-04",
  "stress_score": 2,
  "time_zone": "America/Chicago"
}
```

The response shape includes `prediction`, `warnings`, and `explanation`. Manual prediction-and-explain returns a `predictionResult` object plus the associated explanation. The independent FastAPI model input is the nested `input_data.current` and `input_data.history` contract documented in `INPUT_CONTRACT.md` and `sample_request.json`.

## 7. Testing and acceptance criteria

| Test | Procedure | Expected result |
|---|---|---|
| Model scoring | `python test_local_v16.py` | Both predictions and anomaly assertions pass |
| Prediction authentication | Call local `/score` with missing/wrong key | HTTP 401 when a server key is configured |
| Web build | `dotnet build` | Successful compilation; review warnings |
| Database schema | `dotnet ef migrations list -- --environment Development` | All required migrations applied to development DB |
| Account isolation | Create two test accounts; generate records under A; sign in as B | B does not see A's prediction history |
| Manual prediction | Use Section 6.1 | Both numerical outputs in valid ranges |
| Input validation | Submit out-of-range stress score or future prediction date in appropriate mode | Request rejected rather than producing a prediction |
| Google OAuth | Connect eligible Fitbit account | Valid callback and connected status |
| Wearable data | Request summary with available measurements | Daily/hourly data and appropriate missing-data warnings |
| Google prediction | Use Section 6.2 | Both predictions, anomaly comparisons, history saved |
| Historical surveys | Submit/update same-date survey; predict on a later day | One survey per user/date; previous scores available; same-day survey excluded |
| Personal anomaly availability | Test with fewer than 3 valid historical days | Personal comparison unavailable; population comparison still available |
| LLM explanation | Test with authorized Foundry identity | Understandable output; no invented metrics, unsupported attribution or diagnoses |
| Persistence | Refresh/relogin after a successful full prediction | User-specific saved results and trends remain available |

### Reproducible sample assertions

`sample_request.json` contains four prior stress survey scores (2.5, 3.0, 2.0, 3.5) and five observed sleep-efficiency values (95, 91, 96, 89, 93). The checked-in test asserts:

- Personal stress baseline = 2.75; 4 days; window ends 2026-11-15.
- Personal sleep baseline = 92.8%; 5 days; window ends 2026-11-16.
- Flat stress history uses a standard deviation floor of 0.25; stress 4.5 against a flat baseline of 2.0 is flagged high.
- A hypothetical sleep value of 70% is flagged low against both personal and population baselines in this fixture.
- Fewer than three eligible personal days gives `available: false`; old records outside the window are ignored.

These are test assertions from the source, not a new execution report. Save the actual terminal output when reproducing the tests. Live Fitbit and generated LLM responses can vary by account, dates, data availability and agent configuration.

## 8. Reproduce model training and reported results

The report identifies the LifeSnaps longitudinal Fitbit and survey dataset as the source. The model branch contains `daily_clean.csv` and `hourly_clean.csv` for training. This guide reproduces training from those cleaned files; raw-to-clean preprocessing is not fully documented in the inspected V16 directory. Include any additional preprocessing scripts, original dataset citation/license and provenance if available. The original dataset's distribution terms must be respected.

In the activated model environment, preserve the submitted trained bundle before retraining:

```bash
cp -R model_bundle_v16 model_bundle_v16_original
python train_nyx_model_v16.py
python test_local_v16.py
```

On Windows, use `Copy-Item -Recurse model_bundle_v16 model_bundle_v16_original` and the provided training batch scripts as appropriate. The training script writes artifacts to `model_bundle_v16`. The Dockerfile is another training route (not the HTTP prediction server).

The models use participant-grouped five-fold cross-validation (`GroupKFold`), preventing the same participant from appearing in both training and validation groups within a fold. Candidate regressors include Extra Trees, Random Forest, Gradient Boosting and Histogram Gradient Boosting. The final stress regressor predicts the survey-derived 1–5 score directly. The final sleep regressor predicts a delta added to a reference sleep baseline; the reconstructed prediction is clipped to 0–100%. The preprocessing pipeline handles missing measurements using median imputation and missing-value indicators. The sleep pipeline includes variance filtering and selection of 60 features.

### Reported V16 evaluation (checked-in `metadata.json`)

| Model | Evaluation rows | MAE | Baseline MAE | R² |
|---|---:|---:|---:|---:|
| Stress — Gradient Boosting | 2,290 | 0.8499 points | 0.9012 points | 0.1013 |
| Next-night sleep — Random Forest baseline + delta | 3,537 | 2.3104 percentage points | 3.3783 percentage points | 0.7388 |

Read the metrics directly from the generated metadata:

```bash
python -c 'import json; from pathlib import Path; m=json.loads(Path("model_bundle_v16/metadata.json").read_text()); print(json.dumps({k:m[k] for k in ("winners","metrics","sleep_architecture_comparison","validation")}, indent=2))'
```

Compare your output with the submitted bundle's metadata and record differences. These are cross-validation metrics recorded in the source artifact, not clinical validation or a guarantee of future accuracy. The stress result is only a modest improvement over the baseline; the sleep result should also be compared with the personal-baseline-only experiment in metadata. Exact reproducibility may depend on matching the original cleaned inputs, Python/package versions and numerical environment. Capture `python -m pip freeze`, `python --version`, and the Git revision for the run.

### Anomaly detection rules

The statistical detector compares each predicted target against two separate baselines. Personal stress uses actual survey scores from D−7 through D−1; personal sleep uses measured sleep efficiency from D−6 through D, because its prediction is for the following night. A minimum of three distinct eligible days is required. Population comparisons use the training-set mean and standard deviation stored in metadata. The detector uses `z = (prediction - baseline) / std_used`, flagging `abs(z) >= 2`. Personal standard deviation is floored at 0.25 stress points and 2 sleep percentage points. The overall target is flagged if either available comparison flags it. An unavailable personal comparison is not evidence that the value is normal. This is statistical anomaly detection, not a separately trained neural-network anomaly model.

## 9. Cloud deployment

The implemented system uses two Azure App Service applications (ASP.NET web and Python FastAPI), Azure Database for PostgreSQL and Microsoft Foundry. To reproduce the cloud architecture in an authorized subscription:

1. Provision PostgreSQL, a database and appropriately restricted application credentials; configure network access and TLS. Apply the reviewed EF migrations against the intended database after backup.
2. Deploy the original V16 FastAPI deployment source (obtain it from the team) together with `score.py`, `nyx_v16_features.py`, the trained model bundle and compatible pinned dependencies. Configure `NYX_API_KEY` securely and a startup command matching that deployment's entry point. Verify `/health` and authenticated `/score`.
3. Provision a .NET 8 Azure App Service for the web application. Configure the environment keys in Section 4.4. Use the production HTTPS callback and register it in Google Cloud. Ensure runtime Azure identity has required Foundry access.
4. Configure deployment from `feature/final-nyx-integration` using GitHub Actions and an authorized Azure deployment identity. The repository contains `.github/workflows/feature-final-nyx-integration_nyxinsights-web.yml` and older branch workflows; disable obsolete workflows targeting the same production application to prevent accidental replacement.
5. Verify the application, Google authorization, predictor, explanation and persistence using Section 7. Configure a custom domain/TLS if desired.

The exact cloud subscription, secret values, role assignments, model deployment identifier and production wrapper are not distributed in this document. A complete independent cloud deployment requires those resources or equivalent replacements. The local route above allows numerical and database testing without deploying Azure resources.

## 10. Known issues and limitations

- **Experimental predictions:** Stress is a subjective survey-derived estimate, not a Fitbit Stress Management Score or medical measurement. The report describes a mood-to-score mapping; a simple UI stress rating is an approximation and has not been demonstrated to be equivalent to a validated clinical survey. The model has not been clinically validated or established as accurate for every demographic.
- **Limited predictive accuracy:** Stress R² is approximately 0.10. Sleep performance depends substantially on personal history and reference baseline availability. Outputs should not be interpreted as diagnoses or guarantees.
- **Missing data:** Google Health does not necessarily supply every training feature. Some inputs, such as mindfulness or exertion measurements, may be unavailable. Missing values must not be replaced with invented measurements or treated as zero activity. Current-day wearable totals may be incomplete.
- **Insufficient personal history:** At least three eligible days are required for personal anomaly comparisons. Population comparisons can remain available. The long-window sleep regression reference is distinct from the seven-day anomaly baseline; the reference can fall back to current observed sleep or a population training mean.
- **Google OAuth:** Consent, test-user access, token expiration/revocation, API quotas and exact redirect URI matter. Reconnect if necessary. Local and Azure Data Protection keys can differ; use separate development accounts/databases to avoid token decryption conflicts.
- **External dependencies:** Google Health, Foundry and hosted Azure resources may be unavailable or require authorized accounts, permissions and paid cloud usage. Offline model tests remain possible.
- **LLM limitations:** Generated explanations are not guaranteed factual. The refined Google Health prompt and the older Manual Entry prompt are not identical in the reviewed source. Do not interpret LLM-selected observations as measured feature attribution, causal effects or a calculated stress-sleep correlation. Missing baselines should be acknowledged rather than invented.
- **Security and privacy:** Use synthetic or consented test data, isolated accounts and least privilege. Do not expose cookies, API keys, connection strings or OAuth tokens. The source includes diagnostic routes and can expose detailed explanation errors; review authorization, error sanitization, CSRF protection, data retention and data sharing before a public production rollout. Rotate any previously exposed credentials.
- **Reproduction gaps:** The exact original deployed FastAPI wrapper and complete Python dependency lock are not in the two inspected revisions. The local wrapper provided here is a compatible substitute. Raw-to-clean data preparation and complete original cloud configuration are not independently reproducible from these branches alone.

### Troubleshooting

| Symptom | What to check |
|---|---|
| .NET SDK not found | Install SDK compatible with `global.json` |
| PostgreSQL connection/migration error | Database host, password, firewall, TLS, migration target |
| Google redirect_uri_mismatch or localhost redirect in production | Exact configured callback in both Google Cloud and app environment |
| Google Health HTTP 500 after switching environments | OAuth token encryption keys; reconnect in the isolated development account; inspect response and logs |
| Predictor HTTP 401 | Matching `NYX_API_KEY` and web `NyxPredictor:ApiKey` |
| Web prediction HTTP 502 | Check configured scoring URI, predictor health, API key, response shape and upstream Google Health errors |
| Foundry HTTP 403 / agents.write | Check executing Azure identity, project scope and appropriate RBAC role |
| Model fails to unpickle | Recreate compatible Python/scikit-learn environment, or retrain using the supplied script |
| No personal anomaly baseline | Collect sufficient actual historical survey/sleep data; do not fabricate values |

Use server-side logs and redacted response bodies for troubleshooting. Do not share authorization or Cookie headers.

## 11. Submission checklist

- [ ] Submit the web branch and exact commit reference, plus the V16 model branch and exact commit reference.
- [ ] Include this README at the web repository root and the model-specific documentation.
- [ ] Include original FastAPI deployment source and dependency versions (or clearly label the supplied local wrapper as an alternative).
- [ ] Confirm the supplied data may be redistributed and document its provenance/license.
- [ ] Verify both fresh checkouts, database migrations, offline model tests and web startup on a clean development environment.
- [ ] Record actual test output and any deviations from the reported metrics; document remaining issues honestly.
- [ ] Remove secrets and sensitive real-user records from submission artifacts; distribute authorized configuration separately.

**Verification scope:** Documentation was prepared from the inspected GitHub revisions and the team's capstone report. It does not assert that a clean installation, retraining run, cloud deployment or all acceptance tests have been executed as part of preparing this README. The local compatibility wrapper is newly supplied, not retrieved from the live Azure service.
