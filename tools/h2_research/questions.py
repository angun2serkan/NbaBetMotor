"""Research questions, nested/alternative input comparisons and R12 hypotheses in display order."""
from dataclasses import dataclass


@dataclass(frozen=True)
class Candidate:
    feature: str
    variant: str
    comparator: str
    hypothesis: str
    status: str = "R12’de sınanacak"


@dataclass(frozen=True)
class Study:
    question_id: str
    step: str
    title: str
    question: str
    primary: str
    # Explicit comparators avoid treating the alternative R08 input families as nested steps.
    parents: dict
    interpretation: str
    candidates: tuple


STUDIES = (
    Study("H01", "R04", "Geçmiş süre, rol ve güncel H1",
          "Geçmiş H1/H2 kullanımı ve rol biliniyorken bu maçın H1 süresi H2 için ne kadar bilgi ekliyor?", "h1",
          {"history": None, "h1": "history"},
          "Geçmiş kart ve rol bilgisi her iki sürümde de bulunduğundan bu deney onların tek tek katkısını ölçmez.",
          (Candidate("Güncel H1 süresi ve H1’i sıfır olan kadro kaydı", "h1", "history",
                     "Takım dakikaları dağıtıldıktan sonra da güncel H1 girdisinin farklı rotasyon rollerinde kazanç sağlaması bekleniyor."),)),
    Study("H02", "R05", "Süre trendi, kadro ve takım değişimi",
          "Son maçların süre eğimi, rotasyondaki eksikler ve takım değişimi mevcut H1 ve geçmiş sürelerin ötesinde bilgi veriyor mu?",
          "transfer", {"base": None, "trend": "base", "context": "trend", "transfer": "context"},
          "Kadro eksikleri ve transfer gözlemleri koşullar arasındaki farkları gösterir. Koçun karar nedenini kaydetmez.",
          (Candidate("Trend, öncelikli takım arkadaşının yokluğu ve yeni takım geçmişi", "transfer", "base",
                     "Trend, kadro eksiği ve takım değişimini ayrı çıkararak özellikle ilk yeni takım maçlarında ve öncelikli oyuncu yokken fayda araştırılacak.",
                     "Koşula bağlı sınanacak"),)),
    Study("H03", "R06", "Oyuncunun normalinden sapma ve Q1/Q2 süreleri",
          "Bir oyuncunun H1 süresi kendi geçmişinden saptığında Q1/Q2 dağılımı ikinci yarı beklentisini değiştiriyor mu?",
          "quarters", {"base": None, "deviation": "base", "quarters": "deviation"},
          "Yeterli geçmişi bulunan ortak oyuncu-maçlar ölçülür. Geçmişi eksik adayların sayısı ayrıca gösterilir.",
          (Candidate("Kişisel H1 sapması ile Q2 ve Q1 süre farkı", "quarters", "base",
                     "Güncel H1 sabitken kişisel sapma ve çeyrek dağılımını tek tek çıkararak süre değişiminin hangi rol ve sezonlarda tahmin edilebildiği ölçülecek."),)),
    Study("H04", "R07", "İlk yarı faul yükü",
          "H1 süresi, rol ve kadro koşulları hesaba katıldığında faullerin düzeyi ve çeyrek dağılımı H2 tahminine ne ekliyor?",
          "quarters", {"base": None, "linear": "base", "categories": "base", "quarters": "categories"},
          "Toplam faul ve faul düzeyleri aynı başlangıca göre alternatif gösterimlerdir. Q1/Q2 faul farkı kategorili sürüme eklenir.",
          (Candidate("Faul sayısının düzeyi ve Q1/Q2 dağılımı", "quarters", "base",
                     "İlk beş ve yedeklerde yüksek faul yükünün ek katkısı, H1 süresi ve kadro girdileri korunarak sınanacak.",
                     "Koşula bağlı sınanacak"),)),
    Study("H05", "R08", "İlk yarı üretimi ve oyuncunun kendi normali",
          "Ham H1 istatistikleri ile aynı süre için kişisel üretim beklentisinden sapma, H2 süresini ne kadar açıklıyor?",
          "raw", {"base": None, "raw": "base", "deviation": "base", "combined": "raw",
                  "shooting": "base", "handling": "base", "rebounds": "base", "defense": "base"},
          "Kişisel sapmalar geçmiş kartlarda oyuncunun H1 süresine göre beklenen üretimle hesaplanır. Her istatistik ailesi aynı temelle karşılaştırılır.",
          (Candidate("Ham ilk yarı box-score üretimi", "raw", "base",
                     "H1 süresi ve rolü modelde tutarak ham üretimin şut, ribaund, top kullanımı ve savunma gruplarını ayrı çıkaracağız."),
           Candidate("Ham üretime eklenen kişisel üretim sapmaları", "combined", "raw",
                     "Ham üretim sabitken kişisel sapmanın etkisi, yeterli geçmişe sahip aynı oyuncu-maçlar üzerinde model ve rol bazında tekrar ölçülecek.",
                     "Koşula bağlı sınanacak"))),
    Study("H06", "R09", "Devre farkı, oyuncu rolü ve geçmiş Q4",
          "Takımın devredeki farkı, oyuncunun rotasyon rolü ve geçmiş son çeyrek kullanımı birlikte H2 tahminine ne katıyor?",
          "q4", {"base": None, "margin": "base", "role_margin": "margin", "q4": "role_margin"},
          "R09 temeli, R08 ham H1 girdileriyle R09 örnekleminde yeniden eğitildi. Q4 geçmişi aynı takım dönemindeki önceki dört kadro kaydından gelir.",
          (Candidate("Devre farkının yönü, büyüklüğü ve oyuncu rolüyle etkileşimi", "role_margin", "base",
                     "Fark ve rol etkileşiminin takım dakika tahsisinden sonra ilk beş ve yedeklerde sağladığı ek kazanç ölçülecek."),
           Candidate("Geçmiş Q4 oynama oranı, ortalama süre ve gözlem sayısı", "q4", "role_margin",
                     "Rol ve devre farkı korunurken geçmiş Q4 girdilerini çıkarmanın sonraki maç hatasını artırıp artırmadığı ölçülecek."))),
)
