using System;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Text;

namespace SMTP_Task
{
    class Program
    {
        static void Main()
        {
            Console.OutputEncoding = Encoding.UTF8;
            string smtpServer = "smtp.yandex.ru";
            int port = 587;
            string senderEmail = "student2026@yandex.ru";
            string senderPassword = "1234567890";
            string recipientEmail = "teacher2026@mail.ru";

            string filePath = Path.Combine(AppContext.BaseDirectory, "report.txt");
            File.WriteAllText(filePath, "Этот файл создан программно в рамках задания по SMTP.");

            SmtpClient client = new SmtpClient(smtpServer, port);
            MailMessage message = new MailMessage();
            Attachment attachment = new Attachment(filePath);

            try
            {
                client.EnableSsl = true;
                client.Timeout = 15000;
                client.Credentials = new NetworkCredential(senderEmail, senderPassword);

                message.From = new MailAddress(senderEmail, "Студент");
                message.To.Add(new MailAddress(recipientEmail));
                message.Subject = "Практическая работа по SMTP";
                message.Body = @"
                    <h2>Test</h2>
                    <ul>
                        <li>Test</li>
                    </ul>";
                message.IsBodyHtml = true;

                message.Attachments.Add(attachment);

                client.Send(message);
                Console.WriteLine("Письмо успешно отправлено!");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Ошибка при отправке: " + ex.Message);
            }
            finally
            {
                attachment.Dispose();
                message.Dispose();
                client.Dispose();
            }
        }
    }
}
