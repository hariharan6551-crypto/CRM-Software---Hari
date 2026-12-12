#!/usr/bin/env python3
"""Insert exactly 5,000 deterministic, clearly tagged TEST member profiles using PostgreSQL COPY."""

from __future__ import annotations

import argparse
import csv
import datetime as dt
import os
import random
import shutil
import subprocess
import sys
import tempfile
import uuid
from collections import Counter
from pathlib import Path

COUNT = 5000
REFERENCE_DATE = dt.date(2026, 12, 12)
NAMESPACE = uuid.UUID("c23a2f53-96a1-4d7e-a893-89a6764c73df")
TIERS = ("Bronze", "Silver", "Gold", "Platinum", "VIP")
COMPANY_WORDS = ("Collective", "Systems", "Ventures", "Studios", "Partners", "Works", "Group")
COMPANY_ADJECTIVES = ("Aurora", "Cedar", "Orchid", "Harbour", "Summit", "Indigo", "Juniper", "Cobalt", "Willow", "Atlas")
STREETS = ("Morrowfield Crescent", "Silverfern Walk", "Juniper Vale", "Northstar Terrace", "Wattlebrook Lane", "Cedarstone Avenue", "Bluehaven Road", "Amberleaf Close", "Westmere Gardens", "Cloudberry Street", "Maplewind Way", "Sunridge Mews", "Orchid Park Drive", "Riversong Crescent", "Alderlight Road", "Brightwater Lane")
ADDRESS_NOTES = (
	"Synthetic international profile for search and form-validation testing.",
	"Generated TEST-only contact record; no real person or communications consent.",
	"Fictional member profile for pagination and country-filter testing.",
	"Synthetic address and contact details; do not contact or grant access.",
	"Generated test record for CRM registration workflow verification.",
	"TEST DATA only; membership remains inactive and no payment was recorded.",
	"Synthetic profile created for international data-format validation.",
	"Fictional contact record; excluded from live member and revenue reporting.",
)

# Cities and postal codes are real public locality formats; street addresses and
# contact details are synthesized. Numbers deliberately start with an
# unallocated-looking zero block and are never enabled for messaging or access.
COUNTRIES = [
	{"code":"IN","dial":"91","digits":10,"first":"Aarav Aanya Aditya Ananya Arjun Diya Ishaan Kavya Meera Rohan Saanvi Vihaan Anika Devika Kiran Nikhil Priya Rahul Tara Zoya".split(),"last":"Sharma Patel Iyer Nair Reddy Gupta Menon Singh Das Joshi Rao Kapoor Mehta Kulkarni Khan Bose Verma Pillai Thomas".split(),"places":[("Chennai","Tamil Nadu","600001"),("Bengaluru","Karnataka","560001"),("Mumbai","Maharashtra","400001"),("New Delhi","Delhi","110001"),("Hyderabad","Telangana","500001")]},
	{"code":"AU","dial":"61","digits":9,"first":"Charlotte Liam Isla Noah Olivia Oliver Amelia Jack Mia Henry Ava Leo Sophie Lucas Ruby Thomas Grace Ethan Chloe William".split(),"last":"Nguyen Smith Wilson Brown Taylor Martin Thompson Anderson Walker White Bennett Clarke Hughes Wilson Cooper Kelly Edwards Reid".split(),"places":[("Sydney","New South Wales","2000"),("Melbourne","Victoria","3000"),("Brisbane","Queensland","4000"),("Perth","Western Australia","6000"),("Adelaide","South Australia","5000")]},
	{"code":"US","dial":"1","digits":10,"first":"Olivia Liam Emma Noah Ava Elijah Sophia James Isabella Lucas Mia Mateo Charlotte Ethan Amelia Benjamin Harper Alexander Evelyn".split(),"last":"Miller Johnson Williams Brown Jones Garcia Davis Rodriguez Wilson Martinez Anderson Thomas Taylor Moore Jackson Lee Martin Perez Thompson".split(),"places":[("New York","New York","10001"),("Chicago","Illinois","60601"),("Seattle","Washington","98101"),("San Francisco","California","94102"),("Austin","Texas","78701")]},
	{"code":"GB","dial":"44","digits":10,"first":"Amelia Oliver Isla George Ava Arthur Freya Harry Lily Noah Florence Oscar Evie Leo Poppy Jack Rosie Alfie Grace Theo".split(),"last":"Smith Jones Taylor Brown Wilson Davies Evans Thomas Roberts Johnson Walker Wright Thompson Robinson Hall Lewis Clarke Young".split(),"places":[("London","England","SW1A 1AA"),("Manchester","England","M1 1AE"),("Edinburgh","Scotland","EH1 1YZ"),("Cardiff","Wales","CF10 1EP"),("Belfast","Northern Ireland","BT1 5GS")]},
	{"code":"CA","dial":"1","digits":10,"first":"Olivia Liam Charlotte Noah Emma Lucas Chloe Ethan Sophie Jacob Amelia Owen Maya Benjamin Alice Logan Zoe William".split(),"last":"Tremblay Martin Roy Gagnon Lee Wilson Brown Taylor Campbell Anderson Thompson Nguyen Patel Singh Chen MacDonald Bouchard".split(),"places":[("Toronto","Ontario","M5H 2N2"),("Vancouver","British Columbia","V6B 1A1"),("Montreal","Quebec","H2Y 1C6"),("Calgary","Alberta","T2P 1J9"),("Ottawa","Ontario","K1P 5G4")]},
	{"code":"DE","dial":"49","digits":10,"first":"Mia Leon Hannah Elias Emma Noah Emilia Finn Clara Jonas Sophia Ben Anton Lina Paul Marie Felix Lena Jakob".split(),"last":"Mueller Schmidt Schneider Fischer Weber Meyer Wagner Becker Schulz Hoffmann Koch Bauer Richter Klein Wolf Schroeder Neumann".split(),"places":[("Berlin","Berlin","10115"),("Munich","Bavaria","80331"),("Hamburg","Hamburg","20095"),("Cologne","North Rhine-Westphalia","50667"),("Frankfurt","Hesse","60311")]},
	{"code":"FR","dial":"33","digits":9,"first":"Emma Gabriel Louise Raphael Jade Louis Alice Adam Chloe Hugo Lea Jules Manon Nathan Camille Leo Ines Arthur Sarah Theo".split(),"last":"Martin Bernard Dubois Thomas Robert Richard Petit Durand Leroy Moreau Simon Laurent Lefebvre Michel Garcia David Bertrand Roux".split(),"places":[("Paris","Ile-de-France","75001"),("Lyon","Auvergne-Rhone-Alpes","69002"),("Marseille","Provence-Alpes-Cote dAzur","13001"),("Bordeaux","Nouvelle-Aquitaine","33000"),("Toulouse","Occitanie","31000")]},
	{"code":"IT","dial":"39","digits":10,"first":"Sofia Leonardo Giulia Francesco Aurora Alessandro Alice Lorenzo Emma Mattia Ginevra Tommaso Beatrice Andrea Vittoria Riccardo Chiara Edoardo Elena".split(),"last":"Rossi Russo Ferrari Esposito Bianchi Romano Colombo Ricci Marino Greco Bruno Gallo Conti De Luca Mancini Costa Giordano Rizzo".split(),"places":[("Rome","Lazio","00184"),("Milan","Lombardy","20121"),("Florence","Tuscany","50121"),("Turin","Piedmont","10121"),("Naples","Campania","80133")]},
	{"code":"ES","dial":"34","digits":9,"first":"Lucia Hugo Sofia Mateo Martina Pablo Valeria Daniel Alba Lucas Carmen Alejandro Elena Diego Sara Adrian Paula Mario".split(),"last":"Garcia Rodriguez Gonzalez Fernandez Lopez Martinez Sanchez Perez Gomez Martin Jimenez Ruiz Hernandez Diaz Moreno Alvarez Romero".split(),"places":[("Madrid","Community of Madrid","28001"),("Barcelona","Catalonia","08001"),("Valencia","Valencian Community","46001"),("Seville","Andalusia","41001"),("Bilbao","Basque Country","48001")]},
	{"code":"BR","dial":"55","digits":11,"first":"Ana Miguel Julia Gabriel Beatriz Lucas Helena Pedro Laura Rafael Isabela Enzo Manuela Theo Mariana Davi Camila Joao Clara".split(),"last":"Silva Santos Oliveira Souza Rodrigues Ferreira Alves Pereira Lima Gomes Costa Ribeiro Martins Carvalho Almeida Barbosa".split(),"places":[("Sao Paulo","Sao Paulo","01001-000"),("Rio de Janeiro","Rio de Janeiro","20010-000"),("Brasilia","Federal District","70040-010"),("Curitiba","Parana","80010-000"),("Belo Horizonte","Minas Gerais","30110-000")]},
	{"code":"MX","dial":"52","digits":10,"first":"Sofia Santiago Valentina Mateo Camila Sebastian Ximena Diego Regina Emiliano Renata Leonardo Valeria Gael Natalia Daniel Maria Andres".split(),"last":"Hernandez Garcia Martinez Lopez Gonzalez Perez Rodriguez Sanchez Ramirez Cruz Flores Gomez Morales Reyes Torres Diaz Rivera".split(),"places":[("Mexico City","Mexico City","06000"),("Guadalajara","Jalisco","44100"),("Monterrey","Nuevo Leon","64000"),("Puebla","Puebla","72000"),("Merida","Yucatan","97000")]},
	{"code":"JP","dial":"81","digits":10,"first":"Haruto Yui Ren Sakura Sota Aoi Yuto Mei Riku Hina Kaito Rin Takumi Akari Hinata Mio Yuma Nanami".split(),"last":"Sato Suzuki Takahashi Tanaka Watanabe Ito Yamamoto Nakamura Kobayashi Kato Yoshida Yamada Sasaki Yamaguchi Matsumoto Inoue".split(),"places":[("Tokyo","Tokyo","100-0001"),("Osaka","Osaka","530-0001"),("Kyoto","Kyoto","600-8001"),("Yokohama","Kanagawa","220-0011"),("Sapporo","Hokkaido","060-0001")]},
	{"code":"CN","dial":"86","digits":11,"first":"Wei Fang Lei Jing Hao Lin Mei Chen Yu Xinyi Ming Xiaoyu Yifan Rui Jia Qiang Lihua Wen".split(),"last":"Wang Li Zhang Liu Chen Yang Huang Zhao Wu Zhou Xu Sun Ma Zhu Hu Guo He Gao Lin".split(),"places":[("Beijing","Beijing","100000"),("Shanghai","Shanghai","200000"),("Shenzhen","Guangdong","518000"),("Chengdu","Sichuan","610000"),("Hangzhou","Zhejiang","310000")]},
	{"code":"KR","dial":"82","digits":10,"first":"Seo-yun Min-jun Ji-ho Ha-eun Do-yun Seo-jun Ji-woo Ye-jun Soo-ah Eun-woo Yu-jin Hyun-woo Min-seo Ji-an Tae-yang".split(),"last":"Kim Lee Park Choi Jung Kang Cho Yoon Jang Lim Han Oh Seo Shin Kwon Hwang Ahn Song".split(),"places":[("Seoul","Seoul","04524"),("Busan","Busan","48938"),("Incheon","Incheon","22382"),("Daegu","Daegu","41911"),("Daejeon","Daejeon","35242")]},
	{"code":"TH","dial":"66","digits":9,"first":"Nattapong Siriporn Kanya Anan Pimchanok Chaiya Malee Kittisak Araya Somchai Lalita Thanakorn Suda Preecha Niran".split(),"last":"Srisai Chaiyaporn Boonmee Rattanakosin Saelim Wongchai Suksai Phromma Kittipong Thongchai Saetang Rojanaporn".split(),"places":[("Bangkok","Bangkok","10110"),("Chiang Mai","Chiang Mai","50200"),("Phuket","Phuket","83000"),("Khon Kaen","Khon Kaen","40000"),("Pattaya","Chonburi","20150")]},
	{"code":"ID","dial":"62","digits":10,"first":"Putri Aditya Siti Budi Dewi Rizky Ayu Dimas Intan Bagus Nabila Fajar Rani Arif Wulan Yoga".split(),"last":"Santoso Wijaya Saputra Hidayat Lestari Kurniawan Sari Pratama Setiawan Nugroho Wibowo Purnama Kusuma".split(),"places":[("Jakarta","Jakarta","10110"),("Bandung","West Java","40111"),("Surabaya","East Java","60111"),("Denpasar","Bali","80227"),("Yogyakarta","Yogyakarta","55122")]},
	{"code":"MY","dial":"60","digits":9,"first":"Nur Aisyah Amir Farah Hakim Lim Wei Chen Mei Jia Ravi Kavitha Arjun Priya Siti Daniel Aaron".split(),"last":"Abdullah Tan Lee Lim Wong Ng Ahmad Rahman Singh Kumar Chen Ibrahim Hassan Teoh Lau".split(),"places":[("Kuala Lumpur","Federal Territory of Kuala Lumpur","50000"),("George Town","Penang","10000"),("Johor Bahru","Johor","80000"),("Kota Kinabalu","Sabah","88000"),("Kuching","Sarawak","93000")]},
	{"code":"SG","dial":"65","digits":8,"first":"Jia Wei Ethan Chloe Muhammad Aisha Lucas Hui Min Noah Grace Arjun Nurul Daniel Mei Lin Sarah Ryan".split(),"last":"Tan Lim Lee Ng Wong Chen Kumar Abdullah Koh Chua Goh Seah Pillai Rahman Teo".split(),"places":[("Singapore","Central Region","018956"),("Singapore","North Region","768024"),("Singapore","East Region","408600"),("Singapore","West Region","609601"),("Singapore","North-East Region","550123")]},
	{"code":"PH","dial":"63","digits":10,"first":"Maria Jose Angelo Sofia Miguel Gabriela Daniel Angela Rafael Isabella Andres Liza Paolo Bea Carlo Teresa".split(),"last":"Santos Reyes Cruz Bautista Garcia Mendoza Ramos Flores Gonzales Aquino Castillo Villanueva Dela Cruz Navarro".split(),"places":[("Manila","Metro Manila","1000"),("Quezon City","Metro Manila","1100"),("Cebu City","Cebu","6000"),("Davao City","Davao del Sur","8000"),("Iloilo City","Iloilo","5000")]},
	{"code":"ZA","dial":"27","digits":9,"first":"Lerato Thabo Naledi Sipho Amara Kabelo Zanele Themba Ayanda Mandla Nomsa Lwazi Nandi Sibusiso Amina".split(),"last":"Nkosi Dlamini Ndlovu Khumalo Mokoena Botha Naidoo van der Merwe Jacobs Molefe Maseko Zulu Pillay".split(),"places":[("Cape Town","Western Cape","8001"),("Johannesburg","Gauteng","2001"),("Durban","KwaZulu-Natal","4001"),("Pretoria","Gauteng","0002"),("Gqeberha","Eastern Cape","6001")]},
	{"code":"NZ","dial":"64","digits":9,"first":"Isla Oliver Charlotte Jack Amelia Leo Sophie Noah Ruby Henry Aroha Maia Wiremu Aria Tama".split(),"last":"Smith Williams Brown Taylor Wilson Anderson Thompson Martin Clark Walker Ngata Rangi Patel Fraser".split(),"places":[("Auckland","Auckland","1010"),("Wellington","Wellington","6011"),("Christchurch","Canterbury","8011"),("Hamilton","Waikato","3204"),("Dunedin","Otago","9016")]},
	{"code":"SA","dial":"966","digits":9,"first":"Noura Omar Layan Faisal Sara Abdullah Reem Khalid Aisha Zayd Maryam Youssef Huda Salem Rania".split(),"last":"Alharbi Alqahtani Alotaibi Alzahrani Alghamdi Alshehri Aldosari Almutairi Alsaud Alrashid Alshammari".split(),"places":[("Riyadh","Riyadh Province","11564"),("Jeddah","Makkah Province","21442"),("Dammam","Eastern Province","32241"),("Mecca","Makkah Province","24231"),("Medina","Al Madinah Province","42311")]},
	{"code":"AE","dial":"971","digits":9,"first":"Mariam Hamdan Noor Khalifa Fatima Saeed Aisha Rashid Dana Zayed Reem Majid Amna Sultan Latifa Salim Hessa Tariq Salma Faisal".split(),"last":"Almansoori Almazrouei Alnuaimi Alshamsi Alkhoori Almarri Alfalasi Alketbi Almazrouei Almazroui Alnaqbi Alhameli".split(),"places":[("Dubai","Dubai",None),("Abu Dhabi","Abu Dhabi",None),("Sharjah","Sharjah",None),("Ajman","Ajman",None),("Al Ain","Abu Dhabi",None)]},
	{"code":"TR","dial":"90","digits":10,"first":"Zeynep Yusuf Elif Mehmet Defne Ege Aylin Kerem Deniz Emir Selin Arda Merve Can".split(),"last":"Yilmaz Kaya Demir Celik Sahin Yildiz Yildirim Ozturk Aydin Ozdemir Arslan Dogan Koc".split(),"places":[("Istanbul","Istanbul","34000"),("Ankara","Ankara","06000"),("Izmir","Izmir","35000"),("Bursa","Bursa","16010"),("Antalya","Antalya","07010")]},
	{"code":"EG","dial":"20","digits":10,"first":"Mariam Omar Layla Youssef Nour Ahmed Salma Karim Farida Amr Yasmin Tarek Hany Dalia".split(),"last":"Hassan Mahmoud Ali Ibrahim Mostafa Nasser Salem Farouk Khalil Mansour Abdelrahman Fawzy".split(),"places":[("Cairo","Cairo","11511"),("Alexandria","Alexandria","21500"),("Giza","Giza","12511"),("Luxor","Luxor","85951"),("Aswan","Aswan","81511")]},
	{"code":"NG","dial":"234","digits":10,"first":"Chinedu Adaeze Ngozi Tunde Amara Emeka Ifeoma Olumide Zainab Kofi Amina Chika Tayo Nneka".split(),"last":"Okafor Adeyemi Balogun Eze Ibrahim Musa Nwosu Adebayo Bello Okeke Lawal Obi Danjuma".split(),"places":[("Lagos","Lagos","100001"),("Abuja","Federal Capital Territory","900001"),("Kano","Kano","700001"),("Ibadan","Oyo","200001"),("Enugu","Enugu","400001")]},
	{"code":"KE","dial":"254","digits":9,"first":"Wanjiku Kamau Akinyi Otieno Njeri Mwangi Amina Kiptoo Wambui Barasa Mutua Zuri Juma Nyambura".split(),"last":"Mwangi Otieno Kamau Njoroge Wanjala Kipchoge Ochieng Hassan Kariuki Muthoni Wekesa Maina".split(),"places":[("Nairobi","Nairobi County","00100"),("Mombasa","Mombasa County","80100"),("Kisumu","Kisumu County","40100"),("Nakuru","Nakuru County","20100"),("Eldoret","Uasin Gishu County","30100")]},
	{"code":"NL","dial":"31","digits":9,"first":"Daan Emma Sem Sophie Bram Julia Lucas Sara Finn Eva Noah Lotte Milan Noor Levi".split(),"last":["de Jong","Jansen","de Vries","Bakker","Visser","Smit","Meijer","de Boer","Mulder","de Groot","Bos","Vos","Peters"],"places":[("Amsterdam","North Holland","1012 JS"),("Rotterdam","South Holland","3011 AD"),("Utrecht","Utrecht","3511 CE"),("The Hague","South Holland","2511 BT"),("Eindhoven","North Brabant","5611 EM")]},
	{"code":"IE","dial":"353","digits":9,"first":"Aoife Liam Saoirse Cian Niamh Sean Eoin Orla Finn Maeve Oisin Aidan Fionn Ciara".split(),"last":"Murphy Kelly Byrne Ryan Doyle Walsh Sullivan OBrien Kennedy Lynch Murray Quinn".split(),"places":[("Dublin","County Dublin","D02 X285"),("Cork","County Cork","T12 XH11"),("Galway","County Galway","H91 A8Y4"),("Limerick","County Limerick","V94 H6XK"),("Waterford","County Waterford","X91 P2XE")]},
	{"code":"AR","dial":"54","digits":10,"first":"Mateo Valentina Sofia Santiago Martina Benjamin Lucia Joaquin Camila Tomas Emilia Bautista Delfina".split(),"last":"Gonzalez Rodriguez Gomez Fernandez Lopez Martinez Diaz Perez Sanchez Romero Alvarez Torres".split(),"places":[("Buenos Aires","Buenos Aires","C1001"),("Cordoba","Cordoba","X5000"),("Mendoza","Mendoza","M5500"),("Rosario","Santa Fe","S2000"),("Salta","Salta","A4400")]},
]

FIELDNAMES = (
	"id", "member_number", "full_name", "email", "phone", "company",
	"address_line_1", "address_line_2", "city", "state_province",
	"postal_code", "country_code", "birthday", "gamer_pass_card",
	"card_created_date", "gaming_tier", "enable_sms", "enable_email",
	"enable_push", "enable_door_access", "notes",
)


def make_phone(country: dict[str, object], country_index: int, country_number: int) -> str:
	digits = int(country["digits"])
	serial_digits = digits - 3
	if country_number >= 10 ** serial_digits:
		raise RuntimeError(f"Not enough non-routable synthetic phone values for {country['code']}.")
	national = f"{country_index:03d}{country_number:0{serial_digits}d}"
	return f"+{country['dial']} {national}"


def make_rows(seed: int) -> list[dict[str, object]]:
	rng = random.Random(seed)
	assignments = [country_index for country_index in range(len(COUNTRIES)) for _ in range(COUNT // len(COUNTRIES))]
	assignments.extend(range(COUNT % len(COUNTRIES)))
	rng.shuffle(assignments)
	country_counts: Counter[str] = Counter()
	rows: list[dict[str, object]] = []
	seen_names: set[str] = set()
	today = REFERENCE_DATE
	first_card_date = dt.date(2015, 1, 1)

	for sequence, country_index in enumerate(assignments, start=1):
		country = COUNTRIES[country_index]
		code = str(country["code"])
		country_counts[code] += 1
		local_index = country_counts[code]
		first_names = country["first"]
		surnames = country["last"]
		first = first_names[(local_index - 1) % len(first_names)]
		surname = surnames[((local_index - 1) // len(first_names)) % len(surnames)]
		middle = first_names[(local_index * 7 + country_index) % len(first_names)] if sequence % 5 == 0 else None
		name_parts = [first]
		if middle and middle != first:
			name_parts.append(middle)
		name_parts.append(surname)
		full_name = " ".join(name_parts)
		if full_name in seen_names:
			for candidate_middle in first_names:
				if candidate_middle == first:
					continue
				candidate_name = f"{first} {candidate_middle} {surname}"
				if candidate_name not in seen_names:
					full_name = candidate_name
					break
			else:
				for first_middle in first_names:
					for second_middle in first_names:
						candidate_name = f"{first} {first_middle} {second_middle} {surname}"
						if candidate_name not in seen_names:
							full_name = candidate_name
							break
					if full_name not in seen_names:
						break
				else:
					raise RuntimeError("Could not generate a unique synthetic full name.")
		seen_names.add(full_name)

		city, state, postal_code = rng.choice(country["places"])
		street = rng.choice(STREETS)
		address_line_1 = f"{100 + (sequence * 37) % 8900} {street}"
		address_line_2 = None if sequence % 3 else f"Unit {(sequence % 48) + 1}"
		company = f"{rng.choice(COMPANY_ADJECTIVES)} {rng.choice(COMPANY_WORDS)} {code} {local_index:04d}"
		age = rng.randint(18, 82)
		birthday = today - dt.timedelta(days=age * 365 + rng.randrange(365))
		earliest_card = max(first_card_date, birthday)
		available_days = max(0, (today - earliest_card).days)
		card_date = earliest_card + dt.timedelta(days=rng.randrange(available_days + 1))
		row = {
			"id": str(uuid.uuid5(NAMESPACE, f"nexo-global-test-member-{seed}-{sequence:05d}")),
			"member_number": f"SYN-GLB-{sequence:06d}",
			"full_name": full_name,
			"email": f"synthetic.global.{sequence:05d}@members.clubnex.invalid",
			"phone": make_phone(country, country_index, local_index),
			"company": company,
			"address_line_1": address_line_1,
			"address_line_2": address_line_2,
			"city": city,
			"state_province": state,
			"postal_code": postal_code,
			"country_code": code,
			"birthday": birthday.isoformat(),
			"gamer_pass_card": f"SYN-GLB-CARD-{sequence:06d}",
			"card_created_date": card_date.isoformat(),
			"gaming_tier": rng.choice(TIERS),
			"enable_sms": False,
			"enable_email": False,
			"enable_push": False,
			"enable_door_access": False,
			"notes": "[SYNTHETIC TEST DATA - DO NOT CONTACT] " + rng.choice(ADDRESS_NOTES),
		}
		rows.append(row)

	return rows


def psql_executable() -> str:
	path = shutil.which("psql")
	if path:
		return path
	windows_default = Path(r"C:\Program Files\PostgreSQL\17\bin\psql.exe")
	if windows_default.exists():
		return str(windows_default)
	raise RuntimeError("psql was not found on PATH or in the PostgreSQL 17 Windows installation directory.")


def run_psql(args: list[str], sql_file: Path | None = None, sql: str | None = None) -> str:
	database = os.environ.get("Database__Name", "clubconnect_crm")
	host = os.environ.get("Database__Host", "127.0.0.1")
	port = os.environ.get("Database__Port", "5432")
	password = os.environ.get("Database__MasterPassword")
	if not password:
		raise RuntimeError("Set Database__MasterPassword in the process environment; its value is never printed.")
	env = os.environ.copy()
	env["PGPASSWORD"] = password
	env["PGCLIENTENCODING"] = "UTF8"
	command = [psql_executable(), "-X", "-v", "ON_ERROR_STOP=1", "-h", host, "-p", port,
			   "-U", "crm_master", "-d", database]
	if sql_file:
		command.extend(["-f", str(sql_file)])
	completed = subprocess.run(command, input=sql, text=True, encoding="utf-8", env=env,
							   stdout=subprocess.PIPE, stderr=subprocess.STDOUT, check=False)
	if completed.stdout:
		print(completed.stdout, end="")
	if completed.returncode:
		raise RuntimeError(f"psql exited with status {completed.returncode}.")
	return completed.stdout


def write_copy_sql(path: Path, csv_path: Path) -> None:
	csv_literal = csv_path.as_posix().replace("'", "''")
	columns = ", ".join(FIELDNAMES)
	sql = f"""\\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE synthetic_global_member_import (
	id uuid NOT NULL,
	member_number varchar(24) NOT NULL,
	full_name varchar(100) NOT NULL,
	email varchar(200) NOT NULL,
	phone varchar(40) NOT NULL,
	company varchar(100),
	address_line_1 varchar(160) NOT NULL,
	address_line_2 varchar(160),
	city varchar(100) NOT NULL,
	state_province varchar(100) NOT NULL,
	postal_code varchar(20),
	country_code char(2) NOT NULL,
	birthday date NOT NULL,
	gamer_pass_card varchar(40) NOT NULL,
	card_created_date date NOT NULL,
	gaming_tier varchar(40) NOT NULL,
	enable_sms boolean NOT NULL,
	enable_email boolean NOT NULL,
	enable_push boolean NOT NULL,
	enable_door_access boolean NOT NULL,
	notes varchar(500) NOT NULL
) ON COMMIT DROP;
\\copy synthetic_global_member_import ({columns}) FROM '{csv_literal}' WITH (FORMAT csv, HEADER true, ENCODING 'UTF8')
DO $validate_import$
DECLARE
	imported_count integer;
BEGIN
	SELECT count(*) INTO imported_count FROM synthetic_global_member_import;
	IF imported_count <> {COUNT} THEN
		RAISE EXCEPTION 'Expected {COUNT} staged records, got %', imported_count;
	END IF;
	IF EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY id HAVING count(*) > 1)
	   OR EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY member_number HAVING count(*) > 1)
	   OR EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY full_name HAVING count(*) > 1)
	   OR EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY email HAVING count(*) > 1)
	   OR EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY phone HAVING count(*) > 1)
	   OR EXISTS (SELECT 1 FROM synthetic_global_member_import GROUP BY gamer_pass_card HAVING count(*) > 1) THEN
		RAISE EXCEPTION 'Duplicate generated IDs, member numbers, emails, phones, or card numbers';
	END IF;
	IF EXISTS (
		SELECT 1 FROM synthetic_global_member_import
		WHERE full_name = '' OR email = '' OR phone = '' OR address_line_1 = '' OR city = ''
		   OR state_province = '' OR country_code !~ '^[A-Z]{{2}}$'
		   OR (country_code = 'AE' AND postal_code IS NOT NULL)
		   OR (country_code <> 'AE' AND COALESCE(postal_code, '') = '')
		   OR birthday > current_date OR card_created_date < birthday OR card_created_date > current_date
		   OR gaming_tier NOT IN ('Bronze','Silver','Gold','Platinum','VIP')
		   OR enable_sms OR enable_email OR enable_push OR enable_door_access
		   OR notes NOT LIKE '[SYNTHETIC TEST DATA - DO NOT CONTACT] %'
	) THEN
		RAISE EXCEPTION 'A generated record failed mandatory, privacy, date, tier, or consent validation';
	END IF;
	IF EXISTS (
		SELECT 1 FROM synthetic_global_member_import staged
		JOIN clubcrm.members existing ON existing.id=staged.id OR existing.member_number=staged.member_number
			OR lower(existing.email)=lower(staged.email) OR existing.phone=staged.phone
			OR existing.gamer_pass_card=staged.gamer_pass_card
	) THEN
		RAISE EXCEPTION 'Generated keys conflict with an existing member; no records were inserted';
	END IF;
	IF EXISTS (SELECT 1 FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%') THEN
		RAISE EXCEPTION 'A previous SYN-GLB dataset already exists; refusing to modify or duplicate it';
	END IF;
END;
$validate_import$;
INSERT INTO clubcrm.members
	(id, member_number, full_name, email, phone, company, address_line_1, address_line_2,
	 city, state_province, postal_code, country_code, birthday, gamer_pass_card,
	 card_created_date, gaming_tier, enable_sms, enable_email, enable_push,
	 enable_door_access, notes, membership_category, membership_status, joined_at,
	 created_at, updated_at, record_status)
SELECT id, member_number, full_name, email, phone, company, address_line_1, address_line_2,
	   city, state_province, postal_code, country_code, birthday, gamer_pass_card,
	   card_created_date, gaming_tier, enable_sms, enable_email, enable_push,
	   enable_door_access, notes, 'Synthetic Test', 'Inactive',
	   card_created_date::timestamp AT TIME ZONE 'UTC',
	   card_created_date::timestamp AT TIME ZONE 'UTC',
	   card_created_date::timestamp AT TIME ZONE 'UTC', 'TEST'
FROM synthetic_global_member_import;
DO $verify_insert$
DECLARE
	inserted_count integer;
BEGIN
	SELECT count(*) INTO inserted_count FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST';
	IF inserted_count <> {COUNT} THEN
		RAISE EXCEPTION 'Expected exactly {COUNT} inserted TEST member rows, found %', inserted_count;
	END IF;
END;
$verify_insert$;
COMMIT;
"""
	path.write_text(sql, encoding="utf-8", newline="\n")


def main() -> int:
	parser = argparse.ArgumentParser(description=__doc__)
	parser.add_argument("--seed", type=int, default=20261212, help="Deterministic data-generation seed")
	parser.add_argument("--migration-only", action="store_true", help="Apply only the TEST-isolation schema migration")
	args = parser.parse_args()

	db_dir = Path(__file__).resolve().parent
	migration = db_dir / "012_synthetic_member_isolation.sql"
	if not migration.is_file():
		raise RuntimeError(f"Required migration is missing: {migration}")
	print("Applying additive TEST-data isolation migration; existing member rows are preserved.")
	run_psql([], sql_file=migration)
	if args.migration_only:
		print("Migration applied; no member records were inserted.")
		return 0

	rows = make_rows(args.seed)
	if len(rows) != COUNT:
		raise RuntimeError("Generator did not create exactly 5,000 member rows.")
	for field in ("id", "member_number", "full_name", "email", "phone", "gamer_pass_card"):
		if len({str(row[field]) for row in rows}) != COUNT:
			raise RuntimeError(f"Generator did not create unique values for {field}.")
	country_distribution = Counter(str(row["country_code"]) for row in rows)
	tier_distribution = Counter(str(row["gaming_tier"]) for row in rows)
	with tempfile.TemporaryDirectory(prefix="clubnex_global_members_") as temporary_directory:
		csv_path = Path(temporary_directory) / "synthetic_global_members.csv"
		sql_path = Path(temporary_directory) / "load_synthetic_global_members.sql"
		with csv_path.open("w", encoding="utf-8", newline="") as csv_file:
			writer = csv.DictWriter(csv_file, fieldnames=FIELDNAMES)
			writer.writeheader()
			writer.writerows(rows)
		write_copy_sql(sql_path, csv_path)
		print(f"Loading {COUNT:,} new TEST-tagged rows into clubcrm.members using PostgreSQL COPY.")
		run_psql([], sql_file=sql_path)

	print("\nCountry distribution:")
	for code, count in sorted(country_distribution.items()):
		print(f"  {code}: {count}")
	print("Gaming-tier distribution:")
	for tier in TIERS:
		print(f"  {tier}: {tier_distribution[tier]}")
	print("Communication preferences: SMS=false, email=false, push=false, door access=false for all generated rows.")
	print("\nDatabase validation summary:")
	validation_sql = """
SELECT 'inserted_TEST_rows' AS check_name, count(*)::text AS result FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST'
UNION ALL SELECT 'duplicate_names', count(*)::text FROM (SELECT full_name FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' GROUP BY full_name HAVING count(*)>1) d
UNION ALL SELECT 'duplicate_emails', count(*)::text FROM (SELECT lower(email) FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' GROUP BY lower(email) HAVING count(*)>1) d
UNION ALL SELECT 'duplicate_phones', count(*)::text FROM (SELECT phone FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' GROUP BY phone HAVING count(*)>1) d
UNION ALL SELECT 'duplicate_cards', count(*)::text FROM (SELECT gamer_pass_card FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' GROUP BY gamer_pass_card HAVING count(*)>1) d
UNION ALL SELECT 'missing_required_fields', count(*)::text FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND (full_name IS NULL OR email IS NULL OR phone IS NULL OR address_line_1 IS NULL OR city IS NULL OR state_province IS NULL OR country_code IS NULL OR (country_code <> 'AE' AND postal_code IS NULL))
UNION ALL SELECT 'invalid_birthday_card_dates', count(*)::text FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND (birthday > current_date OR card_created_date < birthday OR card_created_date > current_date)
UNION ALL SELECT 'non_TEST_or_active_rows', count(*)::text FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND (record_status <> 'TEST' OR membership_status <> 'Inactive')
UNION ALL SELECT 'contact_or_door_preferences_enabled', count(*)::text FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND (enable_sms OR enable_email OR enable_push OR enable_door_access)
ORDER BY check_name;
SELECT country_code, count(*) AS records FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST' GROUP BY country_code ORDER BY country_code;
SELECT gaming_tier, count(*) AS records FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST' GROUP BY gaming_tier ORDER BY CASE gaming_tier WHEN 'Bronze' THEN 1 WHEN 'Silver' THEN 2 WHEN 'Gold' THEN 3 WHEN 'Platinum' THEN 4 WHEN 'VIP' THEN 5 END;
SELECT enable_sms, enable_email, enable_push, enable_door_access, count(*) AS records FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST' GROUP BY enable_sms,enable_email,enable_push,enable_door_access ORDER BY records DESC;
SELECT member_number, full_name, city, country_code, gaming_tier, birthday, card_created_date FROM clubcrm.members WHERE member_number LIKE 'SYN-GLB-%' AND record_status='TEST' ORDER BY random() LIMIT 20;
"""
	run_psql([], sql=validation_sql)
	print("Done. TEST profiles are inactive, have no membership or payment, cannot be edited by crm_app, and use .invalid email addresses with all contact/access preferences disabled.")
	return 0


if __name__ == "__main__":
	try:
		raise SystemExit(main())
	except (OSError, RuntimeError, subprocess.SubprocessError) as error:
		print(f"ERROR: {error}", file=sys.stderr)
		raise SystemExit(1)
