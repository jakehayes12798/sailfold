/** Who can read what is stored. The welcome page says this sentence on its own. */
export const operatorAccess = "The person who runs this Sailfold can read the records it stores.";

/**
 * What the web and mobile apps tell every member about who can read their records. Change it only with the owner's
 * approval, and keep it true: the administrator can read whatever Sailfold stores, including documents, call
 * transcripts and anything an assistant saves as a record. Chats and hosted pet Ask threads are not stored or logged.
 */
export const privacyNotice = `${operatorAccess} Sailfold does not save your chats, but the AI service you use may keep them.`;
