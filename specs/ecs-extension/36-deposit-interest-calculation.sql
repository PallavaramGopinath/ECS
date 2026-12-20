-- Run before deploying spec 36. Review the result sets in each ECS database.
BEGIN;
SET LOCAL lock_timeout = '5s';
CREATE TABLE IF NOT EXISTS ecs_td_schedule (
    brcode varchar(11) NOT NULL, yr_id numeric NOT NULL, usr_id numeric NOT NULL,
    businessdate date NOT NULL, payload text NOT NULL,
    PRIMARY KEY (brcode,yr_id), UNIQUE (brcode,businessdate),
    CHECK (extract(month from businessdate)=3)
);
CREATE TABLE IF NOT EXISTS ecs_td_rule (
    brcode varchar(11) NOT NULL, td_id numeric NOT NULL,
    method text NOT NULL CHECK (method IN ('legacy','monthly-v2','contract','review')),
    nextuncounted date, reconciledthroughid numeric,
    PRIMARY KEY (brcode,td_id),
    CHECK ((nextuncounted IS NULL) = (reconciledthroughid IS NULL))
);
-- Makers have no access until a branch administrator grants a row here.
CREATE TABLE IF NOT EXISTS ecs_td_viewer (
    brcode varchar(11) NOT NULL, usr_id numeric NOT NULL, PRIMARY KEY (brcode,usr_id)
);

-- Reconcile imported dates and unverified monthly contracts against original terms.
-- After review set method, first uncovered day and the highest reconciled transaction ID together.
INSERT INTO ecs_td_rule(brcode,td_id,method)
SELECT m.brcode,m.td_id,'review'
FROM termdeposit_master m
JOIN termdeposit_schemes s ON s.brcode=m.brcode AND s.tdscheme_id=m.tdscheme_id
JOIN gen_bank_name b ON b.brcode=m.brcode AND b.bank_type=3
WHERE NOT m.td_delete AND NOT m.accountclosed AND s.tdschemetype IN ('F','C')
  AND (m.compoundfrequency=1 OR m.td_oe)
ON CONFLICT DO NOTHING;

UPDATE map_general m SET fd_excess_intpaid_id = l.id
FROM (SELECT brcode,min(led_id) id FROM fin_ledger
      WHERE brcode='1429' AND NOT led_delete
        AND upper(trim(led_name))='INTEREST RECEIVED ON PRE MATURED FD'
      GROUP BY brcode HAVING count(*)=1) l
WHERE m.brcode=l.brcode AND coalesce(m.fd_excess_intpaid_id,0)=0
 AND EXISTS (SELECT 1 FROM gen_bank_name b WHERE b.brcode=m.brcode AND b.bank_type=3);

-- The host reads a shared menu catalogue. NavMenu gates this link by society and role.
LOCK TABLE menu_main,menu_sub IN SHARE ROW EXCLUSIVE MODE;
DO $$
DECLARE parent integer; owner_branch varchar(11);
BEGIN
 SELECT min(brcode) INTO owner_branch FROM gen_bank_name WHERE bank_type=3;
 IF owner_branch IS NULL THEN RETURN; END IF;
 SELECT min(menu_id) INTO parent FROM menu_main WHERE lower(trim(menu_name))='term deposit'
   AND role='All' AND NOT menu_delete AND voc_status='V';
 IF parent IS NULL THEN
   SELECT coalesce(max(menu_id),0)+1 INTO parent FROM menu_main;
   INSERT INTO menu_main(menu_id,menu_name,menu_icon,menu_delete,voc_status,brcode,role)
   VALUES(parent,'Term Deposit','bi bi-bank',false,'V',owner_branch,'All');
 END IF;
 IF NOT EXISTS (SELECT FROM menu_sub WHERE menu_id=parent AND form_name='ecs-deposit-interest') THEN
   INSERT INTO menu_sub(submenu_id,menu_id,submenu_name,form_name,submenu_delete,brcode,voc_status,submenu_icon)
   SELECT coalesce(max(submenu_id),0)+1,parent,'Deposit Interest Calculation','ecs-deposit-interest',
          false,owner_branch,'V','bi bi-calculator' FROM menu_sub;
 END IF;
END $$;
SELECT brcode,td_id FROM ecs_td_rule WHERE method='review';
SELECT m.brcode,m.fd_excess_intpaid_id FROM map_general m WHERE m.brcode='1429';
COMMIT;
