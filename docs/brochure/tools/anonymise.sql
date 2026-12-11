-- =====================================================================================
-- anonymise.sql: makes the local `ecs_brochure` copy of the ECS database safe to
-- screenshot for the brochure. Every person, society, office and account identifier is
-- replaced with a fictitious value. Amounts are NOT touched here; the capture script
-- rewrites them on each screenshot.
--
--   createdb ecs_brochure
--   pg_dump -Fc ECS | pg_restore -d ecs_brochure --no-owner --no-privileges
--   psql -d ecs_brochure -v ON_ERROR_STOP=1 -f anonymise.sql
--
-- It refuses to run on any database other than ecs_brochure.
-- The `anon` schema it leaves behind holds the ORIGINAL names (needed for the sweep at
-- the end). Drop it when the brochure is finished:  DROP SCHEMA anon CASCADE;
-- =====================================================================================
\set ON_ERROR_STOP on

DO $$ BEGIN
  IF current_database() <> 'ecs_brochure' THEN
    RAISE EXCEPTION 'anonymise.sql runs only on ecs_brochure, not on %', current_database();
  END IF;
END $$;

BEGIN;

DROP SCHEMA IF EXISTS anon CASCADE;
CREATE SCHEMA anon;

-- ---------------------------------------------------------------- helpers
-- Digit permutation with no fixed point. A bijection, so numbers stay unique and keep length.
CREATE FUNCTION anon.digits(t text) RETURNS text LANGUAGE sql IMMUTABLE AS
$$ SELECT translate(t, '0123456789', '5807912643') $$;

CREATE FUNCTION anon.h(t text) RETURNS bigint LANGUAGE sql IMMUTABLE AS
$$ SELECT hashtext(t)::bigint & 2147483647 $$;

CREATE FUNCTION anon.pick(arr text[], k text) RETURNS text LANGUAGE sql IMMUTABLE AS
$$ SELECT arr[1 + (anon.h(k) % array_length(arr, 1))::int] $$;

CREATE FUNCTION anon.male() RETURNS text[] LANGUAGE sql IMMUTABLE AS $$ SELECT ARRAY[
 'ARUNACHALAM','BALAMURUGAN','CHELLADURAI','DHANAPAL','ELANGOVAN','GNANASEKAR','ILAMARAN','JEYAKODI',
 'KALAIARASAN','MANIMARAN','NEDUMARAN','PERIYASAMY','RAJAVELU','SENGUTTUVAN','THIRUMALAI','VADIVELAN',
 'ANBAZHAGAN','BOOPATHY','DURAIRAJ','EZHILARASAN','KATHIRVEL','MUTHUVEL','NALLATHAMBI','PONNUSAMY',
 'SAMBANDAM','THANGAVEL','VEERAMANI','AMUDHAN','ILANCHEZHIAN','KARMEGAM','MAARAN','SELVAKUMARAN',
 'THENNARASU','VETRIVEL','AZHAGESAN','KUMARAGURU','PUGAZHENDHI','SIVAPRAKASAM','THAMIZHSELVAN','VELMURUGAN'] $$;

CREATE FUNCTION anon.female() RETURNS text[] LANGUAGE sql IMMUTABLE AS $$ SELECT ARRAY[
 'AMUDHA','BHAGYALAKSHMI','CHELLAMMAL','DHANALAKSHMI','EZHILARASI','GOMATHI','ILAVARASI','JEYANTHI',
 'KALAISELVI','MANIMEGALAI','NAGAMANI','PONMOZHI','RAJESWARI','SENTHAMARAI','THAMARAISELVI','VADIVU',
 'ANBARASI','BOOMAGAL','DEIVANAI','KAYALVIZHI','MALARKODI','NILAVENI','PAVAI','SEMBIYAL',
 'THENMOZHI','VALLIAMMAL','ARIVUMATHI','KANIMOZHI','MEGALAI','POONGODI','THILAGAVATHI','YAZHINI'] $$;

CREATE FUNCTION anon.initials() RETURNS text[] LANGUAGE sql IMMUTABLE AS $$ SELECT ARRAY[
 'A','B','C','D','E','G','J','K','L','M','N','P','R','S','T','V'] $$;

CREATE FUNCTION anon.streets() RETURNS text[] LANGUAGE sql IMMUTABLE AS $$ SELECT ARRAY[
 'GANDHI STREET','NEHRU STREET','KAMARAJ SALAI','BHARATHI STREET','RAJAJI STREET','TEMPLE STREET',
 'SCHOOL STREET','MAIN ROAD','MARKET STREET','GARDEN STREET','LAKE VIEW ROAD','VIVEKANANDA STREET',
 'THIRUVALLUVAR STREET','PERIYAR STREET','STATION ROAD','CHURCH ROAD'] $$;

CREATE FUNCTION anon.areas() RETURNS text[] LANGUAGE sql IMMUTABLE AS $$ SELECT ARRAY[
 'SAMPLE NAGAR','DEMO COLONY','MODEL TOWN','NEW EXTENSION','EAST PHASE','WEST PHASE','NORTH BLOCK',
 'SOUTH BLOCK','GREEN PARK','RIVER VIEW'] $$;

CREATE FUNCTION anon.person(k text, gender int) RETURNS text LANGUAGE sql IMMUTABLE AS $$
  SELECT anon.pick(CASE WHEN gender = 2 THEN anon.female() ELSE anon.male() END, k || ':n')
         || ' ' || anon.pick(anon.initials(), k || ':i') $$;

-- Words that name the employer or its locality; replaced wherever free text keeps them.
CREATE FUNCTION anon.employer(t text) RETURNS text LANGUAGE sql IMMUTABLE AS $$
  SELECT regexp_replace(regexp_replace(t, '\m(MRF|LUCAS|TVS|TVT|INDEON|SUNDARAM)\M', 'EMPLOYER', 'gi'),
                        '\mPADI\M', 'DEMO NAGAR', 'gi') $$;

-- ---------------------------------------------------------------- originals (for checks)
CREATE TABLE anon.orig_names AS
SELECT DISTINCT upper(btrim(v)) AS n FROM (
  SELECT membername v FROM mem_master UNION ALL SELECT fathername FROM mem_master
  UNION ALL SELECT nomineename FROM mem_master UNION ALL SELECT passingofficername FROM mem_master
  UNION ALL SELECT tdh_name FROM termdeposit_master UNION ALL SELECT nominee1name FROM termdeposit_master
  UNION ALL SELECT nominee2name FROM termdeposit_master
  UNION ALL SELECT btrim(coalesce(first_name,'') || ' ' || coalesce(last_name,'')) FROM users
  UNION ALL SELECT first_name FROM users UNION ALL SELECT last_name FROM users
  UNION ALL SELECT admin_name FROM society_admin_onboarding UNION ALL SELECT decl_name FROM onb_session
  UNION ALL SELECT reporter_name_snapshot FROM support_ticket
  UNION ALL SELECT author_name_snapshot FROM support_message
  UNION ALL SELECT actor_name_snapshot FROM support_event
) x WHERE v IS NOT NULL AND btrim(v) <> '';

-- Name words of 3+ letters, minus generic words that identify nobody.
CREATE TABLE anon.orig_tokens AS
SELECT DISTINCT tok FROM anon.orig_names, regexp_split_to_table(n, '[^A-Z]+') tok
WHERE length(tok) >= 3
  AND tok NOT IN ('MRS','SRI','SMT','THE','AND','LATE','SELF','WIFE','HUSBAND','SON','DAUGHTER','MOTHER',
                  'FATHER','BROTHER','SISTER','DEMO','USER','ADMIN','ADMINISTRATOR','CHECKER','MAKER');
CREATE UNIQUE INDEX ON anon.orig_tokens (tok);

-- A fictitious person whose name is not any original name.
CREATE FUNCTION anon.fresh_person(k text, gender int) RETURNS text LANGUAGE sql STABLE AS $$
  SELECT c FROM (SELECT s, anon.person(k || ':' || s, gender) AS c FROM generate_series(0, 15) s) x
  WHERE c NOT IN (SELECT n FROM anon.orig_names) ORDER BY s LIMIT 1 $$;

CREATE TABLE anon.orig_mem AS
SELECT mem_id, brcode, memberno, upper(btrim(membername)) AS name, gender FROM mem_master;

-- How often each word appears across distinct narrations: frequent non-name words are kept.
CREATE TABLE anon.word_freq AS
SELECT upper(tok) AS tok, count(DISTINCT nar) AS c FROM (
  SELECT DISTINCT voc_narr AS nar FROM fin_voucher_trn WHERE voc_narr IS NOT NULL
  UNION SELECT DISTINCT description FROM fin_voucher_trn WHERE description IS NOT NULL
  UNION SELECT DISTINCT voc_narration FROM fin_voucher WHERE voc_narration IS NOT NULL
) s, regexp_split_to_table(nar, '[^A-Za-z]+') tok
WHERE tok <> '' GROUP BY upper(tok);
CREATE UNIQUE INDEX ON anon.word_freq (tok);

-- Cleans free text: drops any name word and any rare word, permutes numbers of 3+ digits
-- (years 1980-2039 are kept), keeps case and punctuation.
CREATE FUNCTION anon.clean(t text) RETURNS text LANGUAGE plpgsql STABLE AS $$
DECLARE p text; u text; o text := '';
BEGIN
  IF t IS NULL OR btrim(t) = '' THEN RETURN t; END IF;
  FOR p IN SELECT m[1] FROM regexp_matches(t, '([A-Za-z]+|[0-9]+|[^A-Za-z0-9]+)', 'g') AS m LOOP
    u := upper(p);
    IF p ~ '^[A-Za-z]+$' THEN
      IF length(p) <= 2
         OR (NOT EXISTS (SELECT 1 FROM anon.orig_tokens WHERE tok = u)
             AND coalesce((SELECT c FROM anon.word_freq WHERE tok = u), 0) >= 15) THEN
        o := o || p;
      END IF;
    ELSIF p ~ '^[0-9]+$' THEN
      IF length(p) <= 2 OR p ~ '^(19[89][0-9]|20[0-3][0-9])$' THEN o := o || p;
      ELSE o := o || anon.digits(p); END IF;
    ELSE
      o := o || p;
    END IF;
  END LOOP;
  o := btrim(regexp_replace(o, '\s{2,}', ' ', 'g'));
  o := btrim(regexp_replace(o, '^[\s,./-]+|[\s,./-]+$', '', 'g'));
  RETURN o;
END $$;

-- ---------------------------------------------------------------- members (and staff, who are members)
CREATE TABLE anon.new_mem AS
SELECT m.mem_id, anon.fresh_person(m.mem_id::text, m.gender) AS name FROM mem_master m;
CREATE UNIQUE INDEX ON anon.new_mem (mem_id);

UPDATE mem_master m SET
  membername          = n.name,
  fathername          = CASE WHEN m.fathername IS NULL OR btrim(m.fathername) = '' THEN m.fathername
                             ELSE anon.pick(anon.male(), m.mem_id || ':father') END,
  nomineename         = CASE WHEN m.nomineename IS NULL OR btrim(m.nomineename) = '' THEN m.nomineename
                             ELSE anon.fresh_person(m.mem_id || ':nominee', (1 + anon.h(m.mem_id || ':ng') % 2)::int) END,
  passingofficername  = CASE WHEN m.passingofficername IS NULL THEN NULL ELSE 'SECRETARY' END,
  memberno            = anon.digits(m.memberno),
  existing_memberno   = anon.digits(m.existing_memberno),
  perno               = anon.digits(m.perno),
  token_personno      = anon.digits(m.token_personno),
  tickettokengangno   = anon.digits(m.tickettokengangno),
  gpf_no              = anon.digits(m.gpf_no),
  smartcardno         = anon.digits(m.smartcardno),
  sbaccountno         = anon.digits(m.sbaccountno),
  ifsccode            = CASE WHEN m.ifsccode IS NULL OR btrim(m.ifsccode) = '' THEN m.ifsccode
                             ELSE 'DEMO0' || lpad((anon.h(m.mem_id || ':ifsc') % 1000000)::text, 6, '0') END,
  panno               = CASE WHEN m.panno IS NULL OR btrim(m.panno) = '' THEN m.panno
                             ELSE 'DEMO' || chr(65 + (anon.h(m.mem_id || ':p1') % 26)::int)
                                  || lpad((anon.h(m.mem_id || ':p2') % 10000)::text, 4, '0')
                                  || chr(65 + (anon.h(m.mem_id || ':p3') % 26)::int) END,
  aadharno            = CASE WHEN m.aadharno IS NULL OR btrim(m.aadharno) = '' THEN m.aadharno
                             ELSE '9999' || lpad((anon.h(m.mem_id || ':aad') % 100000000)::text, 8, '0') END,
  mobileno            = CASE WHEN m.mobileno IS NULL OR btrim(m.mobileno) = '' THEN m.mobileno
                             ELSE '90000' || lpad((anon.h(m.mem_id || ':mob') % 100000)::text, 5, '0') END,
  alternative_mobileno= CASE WHEN m.alternative_mobileno IS NULL OR btrim(m.alternative_mobileno) = '' THEN m.alternative_mobileno
                             ELSE '90001' || lpad((anon.h(m.mem_id || ':mob2') % 100000)::text, 5, '0') END,
  officephoneno       = CASE WHEN m.officephoneno IS NULL OR btrim(m.officephoneno) = '' THEN m.officephoneno
                             ELSE '044-0000' || lpad((anon.h(m.mem_id || ':off') % 10000)::text, 4, '0') END,
  emailid             = CASE WHEN m.emailid IS NULL OR btrim(m.emailid) = '' THEN m.emailid
                             ELSE 'member' || m.mem_id || '@example.com' END,
  preadd1             = CASE WHEN m.preadd1 IS NULL OR btrim(m.preadd1) = '' THEN m.preadd1
                             ELSE 'NO. ' || (1 + anon.h(m.mem_id || ':d') % 150) || ', ' || anon.pick(anon.streets(), m.mem_id || ':s') END,
  preadd2             = CASE WHEN m.preadd2 IS NULL OR btrim(m.preadd2) = '' THEN m.preadd2
                             ELSE anon.pick(anon.areas(), m.mem_id || ':a') END,
  preadd3             = CASE WHEN m.preadd3 IS NULL OR btrim(m.preadd3) = '' THEN m.preadd3 ELSE 'CHENNAI' END,
  prepin              = CASE WHEN m.prepin IS NULL OR btrim(m.prepin) = '' THEN m.prepin
                             ELSE '6000' || lpad((1 + anon.h(m.mem_id || ':pin') % 99)::text, 2, '0') END,
  peradd1             = CASE WHEN m.peradd1 IS NULL OR btrim(m.peradd1) = '' THEN m.peradd1
                             ELSE 'NO. ' || (1 + anon.h(m.mem_id || ':d') % 150) || ', ' || anon.pick(anon.streets(), m.mem_id || ':s') END,
  peradd2             = CASE WHEN m.peradd2 IS NULL OR btrim(m.peradd2) = '' THEN m.peradd2
                             ELSE anon.pick(anon.areas(), m.mem_id || ':a') END,
  peradd3             = CASE WHEN m.peradd3 IS NULL OR btrim(m.peradd3) = '' THEN m.peradd3 ELSE 'CHENNAI' END,
  perpin              = CASE WHEN m.perpin IS NULL OR btrim(m.perpin) = '' THEN m.perpin
                             ELSE '6000' || lpad((1 + anon.h(m.mem_id || ':pin') % 99)::text, 2, '0') END,
  memberphoto         = NULL,
  memberesignature    = NULL,
  aadharcardpath      = NULL,
  dob                 = m.dob + ((anon.h(m.mem_id || ':dob') % 121) - 60)::int,
  dor                 = m.dor + ((anon.h(m.mem_id || ':dob') % 121) - 60)::int
FROM anon.new_mem n
WHERE n.mem_id = m.mem_id;

UPDATE mem_master SET age = extract(year FROM age(current_date, dob))::int WHERE dob IS NOT NULL AND age IS NOT NULL;

UPDATE mem_address SET
  mem_add1 = CASE WHEN mem_add1 IS NULL OR btrim(mem_add1) = '' THEN mem_add1
                  ELSE 'NO. ' || (1 + anon.h(address_id || ':d') % 150) || ', ' || anon.pick(anon.streets(), address_id || ':s') END,
  mem_add2 = CASE WHEN mem_add2 IS NULL OR btrim(mem_add2) = '' THEN mem_add2 ELSE anon.pick(anon.areas(), address_id || ':a') END,
  mem_city = CASE WHEN mem_city IS NULL OR btrim(mem_city) = '' THEN mem_city ELSE 'CHENNAI' END,
  mem_pin  = CASE WHEN mem_pin IS NULL OR btrim(mem_pin) = '' THEN mem_pin
                  ELSE '6000' || lpad((1 + anon.h(address_id || ':pin') % 99)::text, 2, '0') END;

UPDATE emp_qualification SET qua_institution = 'SAMPLE COLLEGE' WHERE qua_institution IS NOT NULL;
UPDATE emp_job_history SET job_organisation = 'PREVIOUS EMPLOYER' WHERE job_organisation IS NOT NULL;

-- ---------------------------------------------------------------- deposits
UPDATE termdeposit_master t SET
  tdh_name    = coalesce((SELECT n.name FROM anon.new_mem n WHERE n.mem_id = t.mem_id),
                         anon.fresh_person(t.td_id || ':tdh', 1)),
  nominee1name = CASE WHEN t.nominee1name IS NULL OR btrim(t.nominee1name) = '' THEN t.nominee1name
                      ELSE anon.fresh_person(t.td_id || ':nom1', (1 + anon.h(t.td_id || ':g1') % 2)::int) END,
  nominee2name = CASE WHEN t.nominee2name IS NULL OR btrim(t.nominee2name) = '' THEN t.nominee2name
                      ELSE anon.fresh_person(t.td_id || ':nom2', (1 + anon.h(t.td_id || ':g2') % 2)::int) END;

UPDATE sbca_master SET acc_no = anon.digits(acc_no) WHERE acc_no IS NOT NULL;
-- deposit and loan numbers: the same digit map as narrations, so "RD No …" in old narrations still matches
UPDATE termdeposit_master SET td_no = anon.digits(td_no), renewaltd_no = anon.digits(renewaltd_no);
UPDATE loan_master SET loan_no = anon.digits(loan_no) WHERE loan_no IS NOT NULL;

-- ---------------------------------------------------------------- free text and cheques
-- Voucher narrations of the form "<member no> <member name>" get the new number and name.
CREATE TABLE anon.narr_map AS
WITH src AS (
  SELECT DISTINCT voc_narr AS s FROM fin_voucher_trn WHERE voc_narr IS NOT NULL AND btrim(voc_narr) <> ''
  UNION SELECT DISTINCT description FROM fin_voucher_trn WHERE description IS NOT NULL AND btrim(description) <> ''
  UNION SELECT DISTINCT voc_narration FROM fin_voucher WHERE voc_narration IS NOT NULL AND btrim(voc_narration) <> ''
)
SELECT s, anon.employer(anon.clean(s)) AS d FROM src;
CREATE UNIQUE INDEX ON anon.narr_map (s);

UPDATE anon.narr_map nm SET d = anon.digits(o.memberno) || ' ' || n.name
FROM anon.orig_mem o JOIN anon.new_mem n ON n.mem_id = o.mem_id
WHERE substring(nm.s FROM '^\s*([0-9]+)\s') = o.memberno
  AND upper(btrim(regexp_replace(nm.s, '^\s*[0-9]+\s+', ''))) = o.name;

UPDATE fin_voucher_trn t SET voc_narr = nm.d FROM anon.narr_map nm WHERE nm.s = t.voc_narr;
UPDATE fin_voucher_trn t SET description = nm.d FROM anon.narr_map nm WHERE nm.s = t.description;
UPDATE fin_voucher v SET voc_narration = nm.d FROM anon.narr_map nm WHERE nm.s = v.voc_narration;

UPDATE fin_voucher_bank SET fvb_cheque_no = anon.digits(fvb_cheque_no), fvb_reason = anon.clean(fvb_reason),
                            fvb_bank_name = anon.employer(fvb_bank_name);
UPDATE fin_ledger SET led_name = anon.employer(led_name), led_desc = anon.employer(led_desc);
UPDATE loan_disb SET reimcheque_no = anon.digits(reimcheque_no), socdisbcheque_no = anon.digits(socdisbcheque_no);
UPDATE loan_sanction_trn SET paymentdescription = anon.clean(paymentdescription), receiptdescription = anon.clean(receiptdescription);
UPDATE lien SET securitydescription = anon.clean(securitydescription);
UPDATE locker_closures SET remarks = anon.clean(remarks);
UPDATE mem_demand_status SET reject_reason = anon.clean(reject_reason);
UPDATE staging_history SET cheque_no = anon.digits(cheque_no),
  related_account_data = CASE      -- the column is jsonb
    WHEN related_account_data IS NULL OR jsonb_typeof(related_account_data) <> 'object' THEN related_account_data
    WHEN related_account_data ? 'Narration'
      THEN jsonb_set(related_account_data, '{Narration}',
                     to_jsonb(coalesce(anon.clean(related_account_data ->> 'Narration'), '')))
    ELSE related_account_data END;
-- Pending maker lines carry serialised member data; brochure screenshots stage their own.
DELETE FROM staging_details;
DELETE FROM refresh_tokens;

-- ---------------------------------------------------------------- society, offices, users
UPDATE gen_bank_name SET
  bank_name      = CASE brcode WHEN '11005' THEN 'DEMO EMPLOYEES'' CO-OPERATIVE THRIFT AND CREDIT SOCIETY LTD.'
                                ELSE 'MODEL EMPLOYEES'' CO-OPERATIVE THRIFT AND CREDIT SOCIETY LTD.' END,
  bank_shortname = CASE brcode WHEN '11005' THEN 'DEMO ECS' ELSE 'MODEL ECS' END,
  bank_address   = 'NO. 1, SAMPLE STREET',
  bank_address2  = 'DEMO NAGAR',
  bank_city      = 'CHENNAI',
  bank_pincode   = '600000',
  bank_phoneno   = '044-0000 0000',
  bank_fax       = NULL,
  bank_email     = 'office@example.com';

UPDATE society_neft SET
  societyname      = CASE brcode WHEN '11005' THEN 'DEMO EMPLOYEES'' CO-OP THRIFT AND CREDIT SOCIETY LTD.'
                                  ELSE 'MODEL EMPLOYEES'' CO-OP THRIFT AND CREDIT SOCIETY LTD.' END,
  societyemailid   = 'office@example.com',
  societyaccountno = anon.digits(societyaccountno);

-- Pay offices of branch 1429 are named after the employer's real units.
WITH o AS (
  SELECT referid, row_number() OVER (ORDER BY referid) AS rn
  FROM refer_data WHERE refertype = 3 AND brcode = '1429' AND upper(refername) <> 'INOPERATIVE'
)
UPDATE refer_data r SET refername = (ARRAY['HEAD OFFICE','PLANT 1','PLANT 2','PLANT 3','NORTH UNIT','SOUTH UNIT',
  'EAST UNIT','WEST UNIT','REGIONAL OFFICE','SERVICE CENTRE','DEPOT','BRANCH OFFICE','TRAINING CENTRE'])[o.rn]
FROM o WHERE o.referid = r.referid;

-- Staff names typed into the pay settings' duty list.
UPDATE pay_gen_info SET pay_info_name = CASE upper(btrim(pay_info_name))
    WHEN 'R. SELVI' THEN 'K. Thenmozhi' WHEN 'E. MURUGAN' THEN 'S. Vetrivel' ELSE pay_info_name END;

UPDATE users SET first_name = 'Demo', last_name = 'User', email = 'user' || id || '@example.com',
                 mobile_number = NULL, reset_token = NULL;
UPDATE society_admin_onboarding SET admin_name = 'Demo Admin', admin_email = 'admin@example.com';
UPDATE onb_session SET decl_name = CASE WHEN decl_name IS NULL THEN NULL ELSE 'Demo Secretary' END;
UPDATE support_ticket SET reporter_name_snapshot = 'Demo User', description = anon.clean(description);
UPDATE support_message SET author_name_snapshot = 'Demo User';
UPDATE support_event SET actor_name_snapshot = 'Demo User';

COMMIT;

-- ---------------------------------------------------------------- sweep
-- Reports every text column that still holds an original full name (exact value) or an
-- original name word (4+ letters) that is not one of the fictitious names used above.
CREATE TABLE IF NOT EXISTS anon.flag_tokens AS
SELECT tok FROM anon.orig_tokens
WHERE length(tok) >= 4
  AND tok NOT IN (SELECT unnest(anon.male()) UNION SELECT unnest(anon.female())
                  UNION SELECT unnest(regexp_split_to_array(array_to_string(anon.streets() || anon.areas(), ' '), ' ')));
CREATE UNIQUE INDEX IF NOT EXISTS flag_tokens_tok ON anon.flag_tokens (tok);

DROP TABLE IF EXISTS anon.sweep;
CREATE TABLE anon.sweep (col text, exact_hits bigint, token_hits bigint, sample text);

DO $$
DECLARE r record; e bigint; t bigint; s text;
BEGIN
  FOR r IN
    SELECT c.table_name, c.column_name
    FROM information_schema.columns c
    JOIN information_schema.tables tb ON tb.table_schema = c.table_schema AND tb.table_name = c.table_name
                                     AND tb.table_type = 'BASE TABLE'
    WHERE c.table_schema = 'public'
      AND c.data_type IN ('character varying', 'text', 'character', 'json', 'jsonb')
      AND c.column_name NOT IN ('password_hash', 'password_salt', 'security_stamp', 'token')
  LOOP
    EXECUTE format(
      'SELECT count(*) FILTER (WHERE upper(btrim(%1$I::text)) IN (SELECT n FROM anon.orig_names WHERE n LIKE ''%% %%'')),
              count(*) FILTER (WHERE EXISTS (SELECT 1 FROM regexp_split_to_table(upper(%1$I::text), ''[^A-Z]+'') w
                                             WHERE w IN (SELECT tok FROM anon.flag_tokens))),
              left(string_agg(DISTINCT left(%1$I::text, 60), '' | '') FILTER (
                   WHERE EXISTS (SELECT 1 FROM regexp_split_to_table(upper(%1$I::text), ''[^A-Z]+'') w
                                 WHERE w IN (SELECT tok FROM anon.flag_tokens))), 400)
       FROM public.%2$I', r.column_name, r.table_name)
    INTO e, t, s;
    IF e > 0 OR t > 0 THEN
      INSERT INTO anon.sweep VALUES (r.table_name || '.' || r.column_name, e, t, s);
    END IF;
  END LOOP;
END $$;

SELECT col, exact_hits, token_hits FROM anon.sweep ORDER BY token_hits DESC;

-- Employer and locality words left anywhere (the societies directory and constituency lists are
-- public reference data and are skipped).
DO $$
DECLARE r record; n bigint;
BEGIN
  FOR r IN SELECT c.table_name, c.column_name FROM information_schema.columns c
           JOIN information_schema.tables t ON t.table_name = c.table_name AND t.table_schema = c.table_schema
                                           AND t.table_type = 'BASE TABLE'
           WHERE c.table_schema = 'public' AND c.data_type IN ('character varying', 'text', 'character', 'json', 'jsonb')
             AND c.table_name NOT IN ('societies', 'refer_constituency')
  LOOP
    EXECUTE format('SELECT count(*) FROM public.%2$I WHERE %1$I::text ~* ''\m(MRF|LUCAS|TVS|TVT|INDEON|SUNDARAM|PADI)\M''',
                   r.column_name, r.table_name) INTO n;
    IF n > 0 THEN INSERT INTO anon.sweep VALUES (r.table_name || '.' || r.column_name || ' (employer word)', 0, n, NULL); END IF;
  END LOOP;
END $$;

SELECT col, exact_hits, token_hits FROM anon.sweep
WHERE col NOT LIKE 'societies.%' AND col NOT LIKE 'refer_constituency.%'
ORDER BY token_hits DESC;
