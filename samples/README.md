# Samples

Two demo stories with plain HTML forms (no JavaScript), and an API example.

| Sample | Story | Becomes |
|---|---|---|
| [`heat-pump/`](heat-pump/index.html) | A service request with a photo, on Dynamics 365 Customer Service | contact + account (company) + case, photo copied to the case |
| [`kayak/`](kayak/index.html) | A kayak rental on a plain Power Platform environment, in Dutch, with `dd/mm/yyyy`, a newsletter checkbox and a honeypot | contact + *Kayak rental* (your own table) + the optional PDF |
| [`api.sh`](api.sh) | A backend sending JSON with an API key and an `Idempotency-Key` | whatever the web form's rules say |

`rules.json` in each folder holds the rules as the designer stores them (honeypot first, then the real rule), so you can compare your rule with a known-good one.

## Run the forms locally

1. Serve the folder: `python3 -m http.server 8401 --bind 127.0.0.1 --directory samples`.
2. Run the relay on port 8400 against your environment ([development](../docs/development.md#run-the-relay-locally)).
3. Create a web form per sample with **allowed origins** `http://localhost:8401`, **thank-you page** `http://localhost:8401/kayak/thanks.html` and **error page** `http://localhost:8401/kayak/error.html` (or `heat-pump/…`), and locale `nl-BE` for the kayak form.
4. Replace `FORM_KEY` in the sample's `index.html` with the web form's form key and open `http://localhost:8401/kayak/`.
5. Build the rules from `rules.json` in the designer, test them against your first submission and switch them on.

## The *Kayak rental* table

![A kayak rental created from the form, with the booking PDF](../docs/media/app-kayak-rental.png)

The kayak sample writes to a table of your own, to show that rules aren't limited to standard tables. Create it in make.powerapps.com → **Solutions** → your solution (its publisher prefix replaces `kyk_` below) → **New** → **Table**:

| Column | Type | Notes |
|---|---|---|
| Booking (`kyk_name`) | Text, primary column | required |
| Start date (`kyk_startdate`) | Date only | required |
| Kayak type (`kyk_kayaktype`) | Choice | *Single kayak*, *Double kayak* |
| People (`kyk_people`) | Whole number | 1–10 |
| Customer (`kyk_customer`) | Lookup → Contact | |

(The live test created it through the Web API in its own solution with publisher prefix `kyk`, option prefix 10000.) Then add **Kayak rental** to the role *Form Inbox – allowed tables* with Create, Read, Append and Append To ([setup step 4](../docs/setup.md#4-allow-tables-5-min)), and add Contact with Create, Read and Append To. The choice values in `rules.json` (`100000000`, `100000001`) are the defaults for a table created with the default publisher; the designer shows your own values.
