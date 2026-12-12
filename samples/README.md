# Samples

Two demo stories with plain HTML forms (no JavaScript), and an API example.

| Sample | Story | Becomes |
|---|---|---|
| [`heat-pump/`](heat-pump/index.html) | A service request with a photo, on Dynamics 365 Customer Service | contact + account (company) + case, photo copied to the case |
| [`kayak/`](kayak/index.html) | A kayak rental on a plain Power Platform environment, in Dutch, with `dd/mm/yyyy`, a newsletter checkbox and a honeypot | contact + *Kayak rental* (your own table) + the optional PDF |
| [`api.sh`](api.sh) | A backend sending JSON with an API key and an `Idempotency-Key` | whatever the web form's rules say |

`rules.json` in each folder holds the rules as the designer stores them (honeypot first, then the real rule), so you can compare your rule with a known-good one.

## Try the workflows without a tenant

Run the [sample checks](../README.md#run-the-sample-workflows-locally) with Azurite. You can also open either HTML file to explore the form. Submitting it requires a relay and a registered origin.

## Run the forms locally

1. From the repository root, serve the folder with `python3 -m http.server 8401 --bind 127.0.0.1 --directory samples`.
2. Start Azurite with `docker compose up -d` and run the relay on port 8400 against your development environment ([development](../docs/development.md#run-the-relay-locally)).
3. Prepare the [rental table](#the-kayak-rental-table) or use a Customer Service environment with the Case table. Create a web form per sample with **allowed origins** `http://localhost:8401`, **thank-you page** `http://localhost:8401/kayak/thanks.html` and **error page** `http://localhost:8401/kayak/error.html` (or `heat-pump/…`), and locale `nl-BE` for the kayak form.
4. Replace `FORM_KEY` in the sample's `index.html` with the web form's form key and open `http://localhost:8401/kayak/` or `http://localhost:8401/heat-pump/`.
5. Send one synthetic submission to populate the field list. With no rules it should reach *Needs attention*. Build the rules from `rules.json` in the designer, test them on that submission and switch them on. Use **Process again** to run those rules.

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

Enable notes and attachments on the table so the booking PDF can appear on the rental timeline. Then add **Kayak rental** to the role *Form Inbox – allowed tables* with Create, Read, Append and Append To ([setup step 4](../docs/setup.md#4-allow-tables-5-min)), and add Contact with Create, Read and Append To. Use the choice values shown by your designer. The sample values `100000000` and `100000001` depend on the publisher.
