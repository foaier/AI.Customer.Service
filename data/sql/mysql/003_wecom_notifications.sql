UPDATE cs_chat_notification_configuration
SET enabled = 0, chat_group = '{}', version = version + 1
WHERE active_provider <> 'WECOM_ROBOT';
ALTER TABLE cs_chat_notification_configuration
    DROP COLUMN active_provider,
    DROP COLUMN account_code,
    DROP COLUMN base_url,
    DROP COLUMN api_token_ciphertext;
