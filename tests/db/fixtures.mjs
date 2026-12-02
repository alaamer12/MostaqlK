import { randomBytes, randomInt } from "node:crypto";

export function randomSlug(prefix) {
  return `${prefix}-${randomBytes(8).toString("hex")}`;
}

export function randomCredentials(label, displayName) {
  const nonce = randomBytes(8).toString("hex");
  return {
    email: `${label}-${nonce}@example.test`,
    password: `T!${randomBytes(30).toString("base64url")}`,
    displayName: displayName || `${label} ${nonce}`,
  };
}

export function lessonPayload({ seed, staffId, token, overrides = {} }) {
  return {
    title: "اختبار إدارة الدرس المنشور والمسودة",
    seoTitle: `اختبار إدارة الدروس ${token}`,
    headline: "عنوان اختبار لدرس مؤلف يتحقق من الحقول والعلاقات.",
    slug: randomSlug(`lesson-${token}`),
    summary: "هذا نص اختبار يتحقق من حفظ الدرس وعلاقاته بالتصنيفات والفصول وتطبيق قواعد النشر دون استخدام بيانات حقيقية.",
    metaDescription: "وصف اختبار للتحقق من صحة بيانات الدرس والعلاقات وقواعد النشر في بيئة معزولة وآمنة.",
    content: [
      "# درس اختبار للتحقق من الإدارة",
      "هذا محتوى اختبار مؤلف خصيصاً للتحقق من قواعد حفظ الدروس وتحديثها ونشرها في قاعدة بيانات مؤقتة معزولة. لا يحتوي على بيانات مستخدمين حقيقية ولا يتم استخدامه في التطبيق.",
      "يتحقق الاختبار من العلاقات مع المنصة والمجال والموضوع ومستوى الخبرة، ومن إخفاء المسودات عن القراء العامين، ومن رفض البيانات غير المتسقة قبل حفظها.",
      "تساعد هذه الفقرات على تجاوز الحد الأدنى لطول المحتوى المطلوب في المخطط، مع بقاء جميع القيم ضمن الحدود القصوى الموثقة.",
    ].join("\n\n").repeat(4),
    durationSec: 120,
    status: "draft",
    platform: seed.platformMostaql.id,
    interest: seed.interestProposal.id,
    topics: [seed.topicProposal.id],
    level: seed.levelBeginner.id,
    poster: "",
    mediaKind: "none",
    mediaFile: "",
    mediaUrl: "",
    transcript: "",
    publishedAt: "",
    sort: 90,
    author: staffId,
    ...overrides,
  };
}

export function chapterPayload(lessonId, overrides = {}) {
  return {
    lesson: lessonId,
    title: "فصل اختبار لإدارة المحتوى",
    body: "هذا نص فاصل اختبار طويل بما يكفي للتحقق من حفظ الفصول وتحديثها واحترام مدة الدرس الأب في بيئة معزولة.",
    startSec: 0,
    sort: 1,
    ...overrides,
  };
}

export function releasePayload(token, overrides = {}) {
  const number = randomInt(100000, 999999);
  return {
    version: `9.9.${number}`,
    slug: randomSlug(`release-${token}`),
    status: "draft",
    notesAr: "ملاحظات إصدار اختبار للتحقق من إنشاء الإصدارات وإدارة الملفات المصاحبة وقواعد النشر في بيئة مؤقتة معزولة دون بيانات حقيقية.",
    publishedAt: "",
    windowsSupported: true,
    sort: 90,
    ...overrides,
  };
}

export function artifactPayload(releaseId, kind, overrides = {}) {
  const isExe = kind === "windows-x64-portable-exe";
  return {
    release: releaseId,
    kind,
    fileName: isExe ? "test-portable.exe" : "test-portable.zip",
    url: isExe
      ? "https://example.test/releases/test-portable.exe"
      : "https://example.test/releases/test-portable.zip",
    sizeBytes: isExe ? 123456 : 654321,
    sha256: isExe ? "a".repeat(64) : "b".repeat(64),
    sort: isExe ? 1 : 2,
    ...overrides,
  };
}

export function preferencesPayload({ userId, seed, overrides = {} }) {
  return {
    user: userId,
    platforms: [seed.platformMostaql.id],
    interests: [seed.interestProposal.id],
    topics: [seed.topicProposal.id],
    level: seed.levelBeginner.id,
    onboardingCompletedAt: new Date().toISOString(),
    ...overrides,
  };
}

export function activityPayload({ userId, lessonId, overrides = {} }) {
  const now = new Date().toISOString();
  return {
    user: userId,
    lesson: lessonId,
    status: "completed",
    positionSec: 0,
    lastViewedAt: now,
    completedAt: now,
    ...overrides,
  };
}

export function contactPayload(token, overrides = {}) {
  return {
    name: `اختبار الاتصال ${token}`,
    email: `contact-${token}@example.test`,
    reason: "support",
    subject: "رسالة اختبار للتحقق من حفظ التواصل",
    message: "هذه رسالة اختبار مؤقتة للتحقق من إنشاء رسائل التواصل وحفظها ومنع قراءتها أو تعديلها من الجهات غير المخولة.",
    status: "resolved",
    locale: "ar",
    ...overrides,
  };
}
