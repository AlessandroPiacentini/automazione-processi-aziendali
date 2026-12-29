"""Generatori di identificativi italiani VALIDI: CF (via libreria) e IBAN (CIN + mod-97)."""
from codicefiscale import codicefiscale

# ---- IBAN italiano valido: CIN corretto + check digit mod-97 ----
def _cin(abi, cab, conto):
    # conto: 12 caratteri (cifre/lettere), ABI 5, CAB 5
    bban = f"{abi}{cab}{conto}"
    odd = {'0':1,'1':0,'2':5,'3':7,'4':9,'5':13,'6':15,'7':17,'8':19,'9':21,
           'A':1,'B':0,'C':5,'D':7,'E':9,'F':13,'G':15,'H':17,'I':19,'J':21,
           'K':2,'L':4,'M':18,'N':20,'O':11,'P':3,'Q':6,'R':8,'S':12,'T':14,
           'U':16,'V':10,'W':22,'X':25,'Y':24,'Z':23}
    even = {c:(ord(c)-ord('0')) if c.isdigit() else (ord(c)-ord('A')) for c in
            '0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ'}
    s = 0
    for i, ch in enumerate(bban):  # posizione 1-based
        s += odd[ch] if (i % 2 == 0) else even[ch]
    return chr(ord('A') + (s % 26))

def _mod97_check(cin, abi, cab, conto):
    bban = f"{cin}{abi}{cab}{conto}"
    rearranged = f"{bban}IT00"
    num = ''.join(str(ord(c)-55) if c.isalpha() else c for c in rearranged)
    check = 98 - (int(num) % 97)
    return f"{check:02d}"

def gen_iban(rng, abi=None, cab=None):
    abi = abi or f"{rng.randint(1000, 99999):05d}"
    cab = cab or f"{rng.randint(1000, 99999):05d}"
    conto = f"{rng.randint(0, 10**12-1):012d}"
    cin = _cin(abi, cab, conto)
    check = _mod97_check(cin, abi, cab, conto)
    return f"IT{check}{cin}{abi}{cab}{conto}"

def valida_iban(iban):
    s = iban[4:] + iban[:4]
    num = ''.join(str(ord(c)-55) if c.isalpha() else c for c in s)
    return int(num) % 97 == 1

def gen_cf(cognome, nome, sesso, data_nascita, luogo_nascita):
    return codicefiscale.encode(lastname=cognome, firstname=nome, gender=sesso,
                                birthdate=data_nascita, birthplace=luogo_nascita)

if __name__ == "__main__":
    import random
    rng = random.Random(42)
    for _ in range(3):
        ib = gen_iban(rng)
        print(ib, "valida" if valida_iban(ib) else "INVALIDA")
    cf = gen_cf("Rossi","Mario","M","1980-01-15","Milano")
    print("CF", cf)
